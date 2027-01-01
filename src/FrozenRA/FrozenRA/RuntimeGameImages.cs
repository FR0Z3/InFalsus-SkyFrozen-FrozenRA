using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using _K;
using ifapp.Game.Data;

namespace FrozenRA;

/// <summary>
/// Loads game artwork on the Unity main thread and converts it to in-memory GDI+ bitmaps.
/// Nothing is written to disk; idle caches are released by RuntimeGameBridge (option A).
/// </summary>
internal static class RuntimeGameImages
{
	private sealed class Request
	{
		public string Key;
		public bool WantPng;
		public bool Transient;
		public volatile bool Cancelled;
		public IntPtr Bitmap;
		public byte[] Png;
		public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
	}

	private sealed class InFlight
	{
		public Request Request;
		public bool HasTextureHandle;
		public AsyncOperationHandle<Texture2D> TextureHandle;
		public AsyncOperationHandle<Material> MaterialHandle;
		public bool HasMaterialHandle;
	}

	private sealed class JacketRefs
	{
		public AssetReferenceT<Texture2D> Large;
		public AssetReferenceT<Texture2D> Small;
		public AssetReferenceT<Material> LargeMaterial;
		public AssetReferenceT<Material> SmallMaterial;
	}

	private sealed class LoadedTexture
	{
		public Texture2D Texture;
		public bool HasTextureHandle;
		public AsyncOperationHandle<Texture2D> TextureHandle;
		public bool HasMaterialHandle;
		public AsyncOperationHandle<Material> MaterialHandle;
	}

	private static readonly object Gate = new object();
	private static readonly ConcurrentQueue<Request> Pending = new ConcurrentQueue<Request>();
	private static readonly List<InFlight> InFlights = new List<InFlight>();
	private static readonly Dictionary<string, IntPtr> Cache = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, byte[]> PngCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, JacketRefs> Jackets = new Dictionary<string, JacketRefs>(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, string> BaseToId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	private static long _lastActivity = Environment.TickCount64;
	private static long _lastTrim = Environment.TickCount64;
	private static int _trimmedSinceTouch;
	private static int _renderBusy;
	private static int _mainThreadId = -1;
	private static string _refsSignature;
	private static bool _loggedRuntime;
	private static int _packAssetsCount;
	private static int _jacketRefCount;
	private static PackSelectSceneAssets _packAssets;
	private static int _lastLoggedPackCount = -1;

	internal static bool Loaded { get; private set; }

	internal static int CacheCount { get { lock (Gate) { return Cache.Count; } } }

	internal static long LastActivity => Interlocked.Read(ref _lastActivity);

	internal static void Touch()
	{
		Interlocked.Exchange(ref _lastActivity, Environment.TickCount64);
		Interlocked.Exchange(ref _trimmedSinceTouch, 0);
	}

	internal static void EnterRender()
	{
		Interlocked.Increment(ref _renderBusy);
		Touch();
	}

	internal static void ExitRender()
	{
		Interlocked.Decrement(ref _renderBusy);
		Touch();
	}

	internal static void Reset()
	{
		ClearCaches();
		lock (Gate)
		{
			Jackets.Clear();
			BaseToId.Clear();
		}
		Loaded = false;
		_refsSignature = null;
	}

	internal static void ClearCaches()
	{
		lock (Gate)
		{
			foreach (IntPtr value in Cache.Values)
			{
				if (value != IntPtr.Zero)
				{
					AppearanceRenderer.DisposeBitmap(value);
				}
			}
			Cache.Clear();
			PngCache.Clear();
		}
	}

	internal static void Service(DataAccess access)
	{
		_mainThreadId = Thread.CurrentThread.ManagedThreadId;
		if (access != null)
		{
			EnsureRefs(access);
		}
		// Complete asynchronous Addressables loads on the main thread.
		for (int n = InFlights.Count - 1; n >= 0; n--)
		{
			InFlight flight = InFlights[n];
			bool textureDone = !flight.HasTextureHandle || flight.TextureHandle.IsDone;
			bool materialDone = !flight.HasMaterialHandle || flight.MaterialHandle.IsDone;
			if (!textureDone || !materialDone)
			{
				continue;
			}
			InFlights.RemoveAt(n);
			try
			{
				Texture2D texture = null;
				if (flight.HasTextureHandle)
				{
					texture = flight.TextureHandle.Result;
				}
				if (texture == null && flight.HasMaterialHandle)
				{
					Material material = flight.MaterialHandle.Result;
					texture = ExtractTexture(material);
				}
				if ((UnityEngine.Object)(object)texture != (UnityEngine.Object)null)
				{
					ConvertTexture(flight.Request, texture);
				}
			}
			catch (Exception ex)
			{
				Plugin.Logger?.LogWarning((object)("[Runtime] 图片读取失败 " + flight.Request.Key + ": " + ex));
			}
			finally
			{
				if (flight.HasTextureHandle && flight.TextureHandle.IsValid())
				{
					Addressables.Release(flight.TextureHandle);
				}
				if (flight.HasMaterialHandle && flight.MaterialHandle.IsValid())
				{
					Addressables.Release(flight.MaterialHandle);
				}
				flight.Request.Done.Set();
			}
		}
		// Serve at most a few requests per frame so the main thread stays responsive.
		for (int i = 0; i < 3 && Pending.TryDequeue(out Request request); i++)
		{
			bool deferred = false;
			try
			{
				deferred = Process(request, access);
			}
			catch (Exception ex)
			{
				Plugin.Logger?.LogWarning((object)("[Runtime] 图片读取失败 " + request.Key + ": " + ex));
			}
			finally
			{
				if (!deferred)
				{
					request.Done.Set();
				}
			}
		}
	}

	private static bool Process(Request request, DataAccess access)
	{
		string key = request.Key;
		if (request.WantPng)
		{
			lock (Gate)
			{
				if (PngCache.TryGetValue(key, out byte[] cachedPng))
				{
					request.Png = cachedPng;
					return false;
				}
			}
		}
		else
		{
			lock (Gate)
			{
				if (Cache.TryGetValue(key, out IntPtr cachedBitmap) && cachedBitmap != IntPtr.Zero)
				{
					request.Bitmap = cachedBitmap;
					return false;
				}
			}
		}
		LoadedTexture loaded = LoadTexture(key, access);
		if (loaded == null)
		{
			return false;
		}
		bool textureDone = !loaded.HasTextureHandle || loaded.TextureHandle.IsDone;
		bool materialDone = !loaded.HasMaterialHandle || loaded.MaterialHandle.IsDone;
		if (!textureDone || !materialDone)
		{
			InFlights.Add(new InFlight
			{
				Request = request,
				HasTextureHandle = loaded.HasTextureHandle,
				TextureHandle = loaded.TextureHandle,
				HasMaterialHandle = loaded.HasMaterialHandle,
				MaterialHandle = loaded.MaterialHandle
			});
			return true;
		}
		try
		{
			Texture2D texture = loaded.Texture;
			if (texture == null && loaded.HasMaterialHandle)
			{
				texture = ExtractTexture(loaded.MaterialHandle.Result);
			}
			if ((UnityEngine.Object)(object)texture != (UnityEngine.Object)null)
			{
				ConvertTexture(request, texture);
			}
		}
		finally
		{
			ReleaseLoaded(loaded);
		}
		return false;
	}

	private static void ReleaseLoaded(LoadedTexture loaded)
	{
		if (loaded.HasTextureHandle && loaded.TextureHandle.IsValid())
		{
			Addressables.Release(loaded.TextureHandle);
		}
		if (loaded.HasMaterialHandle && loaded.MaterialHandle.IsValid())
		{
			Addressables.Release(loaded.MaterialHandle);
		}
	}

	private static Texture2D ExtractTexture(Material material)
	{
		if ((UnityEngine.Object)(object)material == (UnityEngine.Object)null)
		{
			return null;
		}
		Texture texture = null;
		try
		{
			texture = material.mainTexture;
		}
		catch
		{
		}
		if ((UnityEngine.Object)(object)texture == (UnityEngine.Object)null)
		{
			try
			{
				texture = material.GetTexture("_MainTex");
			}
			catch
			{
			}
		}
		return (UnityEngine.Object)(object)texture == (UnityEngine.Object)null ? null : texture.TryCast<Texture2D>();
	}

	private static void ConvertTexture(Request request, Texture2D texture)
	{
		string key = request.Key;
		try
		{
			if (request.WantPng)
			{
				Texture2D readable = Readback(texture, texture.width, texture.height);
				try
				{
					byte[] png = EncodePng(readable);
					lock (Gate)
					{
						PngCache[key] = png;
					}
					request.Png = png;
				}
				finally
				{
					UnityEngine.Object.Destroy(readable);
				}
			}
			else
			{
				bool transient = key.StartsWith("game:jacket:large:", StringComparison.OrdinalIgnoreCase);
				int target = transient ? 512 : Math.Min(Math.Max(texture.width, texture.height), 1024);
				int w = texture.width;
				int h = texture.height;
				if (transient)
				{
					w = target;
					h = target;
				}
				else if (w > target || h > target)
				{
					float scale = Math.Min((float)target / w, (float)target / h);
					w = Math.Max(1, (int)(w * scale));
					h = Math.Max(1, (int)(h * scale));
				}
				IntPtr bitmap = ToBitmap(texture, w, h);
				if (transient)
				{
					if (request.Done.IsSet || request.Cancelled)
					{
						AppearanceRenderer.DisposeBitmap(bitmap);
						return;
					}
					request.Bitmap = bitmap;
					request.Transient = true;
				}
				else
				{
					lock (Gate)
					{
						Cache[key] = bitmap;
					}
					request.Bitmap = bitmap;
				}
			}
		}
		finally
		{
			// The caller releases the Addressables handle after conversion (or in InFlight completion).
		}
	}

	private static LoadedTexture LoadTexture(string key, DataAccess access)
	{
		if (key.StartsWith("game:jacket:", StringComparison.OrdinalIgnoreCase))
		{
			string[] parts = key.Split(':');
			if (parts.Length < 4)
			{
				return null;
			}
			bool large = string.Equals(parts[2], "large", StringComparison.OrdinalIgnoreCase);
			string baseName = parts[3];
			if (large && !CanStreamLargeJacket())
			{
				// Never block a background export thread on a main-thread load while the game
				// is in gameplay or the editor is open; fall back to the already-cached small jacket.
				large = false;
			}
			JacketRefs refs;
			lock (Gate)
			{
				Jackets.TryGetValue(baseName, out refs);
			}
			if (refs == null)
			{
				refs = BuildJacketRefs(access, baseName);
			}
			AssetReferenceT<Texture2D> reference = (large ? refs?.Large : refs?.Small) ?? refs?.Large ?? refs?.Small;
			if (reference != null)
			{
				LoadedTexture loadedTexture = new LoadedTexture();
				loadedTexture.TextureHandle = reference.LoadAssetAsync();
				loadedTexture.HasTextureHandle = true;
				if (loadedTexture.TextureHandle.IsDone)
				{
					Texture2D result = loadedTexture.TextureHandle.Result;
					if ((UnityEngine.Object)(object)result != (UnityEngine.Object)null)
					{
						loadedTexture.Texture = result;
						return loadedTexture;
					}
					ReleaseLoaded(loadedTexture);
				}
				else
				{
					return loadedTexture;
				}
			}
			AssetReferenceT<Material> materialReference = (large ? refs?.LargeMaterial : refs?.SmallMaterial) ?? refs?.LargeMaterial ?? refs?.SmallMaterial;
			if (materialReference != null)
			{
				LoadedTexture loadedMaterial = new LoadedTexture();
				loadedMaterial.MaterialHandle = materialReference.LoadAssetAsync();
				loadedMaterial.HasMaterialHandle = true;
				if (loadedMaterial.MaterialHandle.IsDone)
				{
					loadedMaterial.Texture = ExtractTexture(loadedMaterial.MaterialHandle.Result);
					if ((UnityEngine.Object)(object)loadedMaterial.Texture != (UnityEngine.Object)null)
					{
						return loadedMaterial;
					}
					ReleaseLoaded(loadedMaterial);
				}
				else
				{
					return loadedMaterial;
				}
			}
			return null;
		}
		if (key.StartsWith("game:pack:", StringComparison.OrdinalIgnoreCase))
		{
			string[] parts = key.Split(':');
			if (parts.Length < 4)
			{
				return null;
			}
			string id = parts[2];
			string variant = parts[3];
			Texture2D texture = PackTexture(access, id, variant);
			if (texture == null && !string.Equals(variant, "cover", StringComparison.OrdinalIgnoreCase))
			{
				texture = PackTexture(access, id, "cover");
			}
			if (texture != null)
			{
				return new LoadedTexture
				{
					Texture = texture
				};
			}
		}
		return null;
	}

	private static bool CanStreamLargeJacket()
	{
		if (PresentationState.Gameplay)
		{
			return false;
		}
		return true;
	}

	private static Texture2D PackTexture(DataAccess access, string id, string variant)
	{
		if (access == null || !ushort.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort packValue))
		{
			return null;
		}
		PackSelectSceneAssets assets = _packAssets ?? access.PackSelectSceneAssets;
		if ((UnityEngine.Object)(object)assets == (UnityEngine.Object)null || (assets.packToAssets?.Length ?? 0) == 0)
		{
			// The previous table object may be destroyed when scenes reload. Refresh lazily only
			// when a pack image is actually requested instead of rescanning every second.
			if (TryPackAssetsFallback())
			{
				assets = _packAssets ?? assets;
			}
		}
		if ((UnityEngine.Object)(object)assets == (UnityEngine.Object)null)
		{
			return null;
		}
		Material material = null;
		try
		{
			PackId packId = default(PackId);
			packId.Value = packValue;
			int count = assets.packToAssets?.Length ?? 0;
			if (packValue >= count)
			{
				// Runtime base table only has the first 8 packs; DLC 8/9 live in the 10-entry table.
				if (TryPackAssetsFallback())
				{
					assets = _packAssets ?? assets;
					count = assets.packToAssets?.Length ?? 0;
				}
				if (packValue >= count)
				{
					return null;
				}
			}
			PackSelectSceneAssets.SongSelectPackAssets entry = assets._Oab(packId);
			bool useSmallCover = packValue >= 1 && packValue <= 6;
			Material completedMaterial = null;
			Material songSelectCompleted = entry.SongSelectLargeCompleted;
			Material packSelectCompleted = entry.PackSelectLargeCompleted;
			if (songSelectCompleted != null && songSelectCompleted.Pointer != (entry.SongSelectLargeNonCompleted?.Pointer ?? IntPtr.Zero))
			{
				completedMaterial = songSelectCompleted;
			}
			else if (packSelectCompleted != null && packSelectCompleted.Pointer != (entry.SongSelectLargeNonCompleted?.Pointer ?? IntPtr.Zero))
			{
				completedMaterial = packSelectCompleted;
			}
			material = variant switch
			{
				"cover" => useSmallCover ? entry.PackSelectNonCompleted : entry.SongSelectLargeNonCompleted, 
				"background" => entry.SongSelectLargeNonCompleted, 
				"completed" => completedMaterial, 
				"small" => entry.PackSelectNonCompleted, 
				_ => entry.SongSelectLargeNonCompleted
			};
			if (variant == "completed")
			{
				if (completedMaterial == null)
				{
					// DLC packs have no separate completed artwork in the original table.
					return null;
				}
			}
		}
		catch
		{
			return null;
		}
		if ((UnityEngine.Object)(object)material == (UnityEngine.Object)null)
		{
			return null;
		}
		Texture texture = null;
		try
		{
			texture = material.mainTexture;
		}
		catch (Exception ex)
		{
			Plugin.Logger?.LogWarning((object)("[Runtime] 曲包材质读取失败 pack=" + id + " variant=" + variant + ": " + ex));
		}
		if ((UnityEngine.Object)(object)texture == (UnityEngine.Object)null)
		{
			try
			{
				texture = material.GetTexture("_MainTex");
			}
			catch
			{
			}
		}
		return (UnityEngine.Object)(object)texture == (UnityEngine.Object)null ? null : texture.TryCast<Texture2D>();
	}

	private static bool TryPackAssetsFallback()
	{
		PackSelectSceneAssets best = null;
		int bestCount = 0;
		long scanStart = Stopwatch.GetTimestamp();
		try
		{
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PackSelectSceneAssets> all = Resources.FindObjectsOfTypeAll<PackSelectSceneAssets>();
			if (all != null)
			{
				for (int i = 0; i < all.Length; i++)
				{
					PackSelectSceneAssets candidate = all[i];
					if ((UnityEngine.Object)(object)candidate == (UnityEngine.Object)null)
					{
						continue;
					}
					int count = 0;
					try
					{
						count = candidate.packToAssets?.Length ?? 0;
					}
					catch
					{
						count = 0;
					}
					if (count > bestCount)
					{
						bestCount = count;
						best = candidate;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Logger?.LogWarning((object)("[Runtime] 查找曲包视觉实例失败: " + ex.GetType().Name + ": " + ex.Message));
		}
		long scanMs = (long)((Stopwatch.GetTimestamp() - scanStart) * 1000.0 / Stopwatch.Frequency);
		if (scanMs >= 100)
		{
			Plugin.Logger?.LogInfo((object)("[Runtime] 曲包视觉表扫描耗时 " + scanMs + " ms（" + bestCount + " 项）"));
		}
		if (best != null && bestCount > 0)
		{
			_packAssets = best;
			_packAssetsCount = bestCount;
			if (_lastLoggedPackCount != bestCount)
			{
				_lastLoggedPackCount = bestCount;
				Plugin.Logger?.LogInfo((object)("[Runtime] 使用完整曲包视觉表：" + bestCount + " 项"));
			}
			return true;
		}
		return false;
	}

	private static void EnsureRefs(DataAccess access)
	{
		SongData songData = access?.SongData;
		if ((UnityEngine.Object)(object)songData == (UnityEngine.Object)null)
		{
			return;
		}
		string signature = RuntimeGameData.Signature + "|" + (songData.songIdJacketMaterials?.Length ?? 0) + "|" + (songData._Hpb?.Count ?? 0);
		if (_refsSignature == signature && Loaded)
		{
			return;
		}
		Dictionary<string, string> baseToId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (songData.allSongInfo != null)
		{
			for (int i = 0; i < songData.allSongInfo.Length; i++)
			{
				SongInfo info = songData.allSongInfo[i];
				if (info != null && !string.IsNullOrEmpty(info.BaseName))
				{
					baseToId[info.BaseName] = info.Id.Value.ToString(CultureInfo.InvariantCulture);
				}
			}
		}
		Dictionary<string, JacketRefs> jackets = new Dictionary<string, JacketRefs>(StringComparer.OrdinalIgnoreCase);
		int directRefs = 0;
		if (songData.songIdJacketMaterials != null)
		{
			for (int j = 0; j < songData.songIdJacketMaterials.Length; j++)
			{
				SongJacketEntry entry = songData.songIdJacketMaterials[j];
				string id = entry.SongId.Value.ToString(CultureInfo.InvariantCulture);
				string baseName;
				lock (Gate)
				{
					baseToId.TryGetValue(id, out baseName);
				}
				if (baseName == null)
				{
					continue;
				}
				jackets[baseName] = new JacketRefs
				{
					Large = entry.JacketLargeTexture,
					Small = entry.JacketSmallTexture,
					LargeMaterial = entry.JacketLargeMaterial,
					SmallMaterial = entry.JacketSmallMaterial
				};
				directRefs++;
			}
		}
		if (jackets.Count == 0 && songData.allSongInfo != null)
		{
			// Runtime clears the serialized array after building internal tables; ask the game's
			// own lookup instead of reading the serialized fields directly.
			for (int k = 0; k < songData.allSongInfo.Length; k++)
			{
				SongInfo info = songData.allSongInfo[k];
				if (info == null || string.IsNullOrEmpty(info.BaseName))
				{
					continue;
				}
				AssetReferenceT<Texture2D> large = null;
				AssetReferenceT<Texture2D> small = null;
				try
				{
					SongInfo copy = info;
					large = songData._fcb(ref copy, true);
				}
				catch
				{
				}
				try
				{
					SongInfo copy2 = info;
					small = songData._fcb(ref copy2, false);
				}
				catch
				{
				}
				if (large != null || small != null)
				{
					jackets[info.BaseName] = new JacketRefs
					{
						Large = large ?? small,
						Small = small ?? large
					};
				}
			}
		}
		// Also collect jacket material references from the runtime dictionary built by the game.
		try
		{
			Il2CppSystem.Collections.Generic.Dictionary<SongId, Il2CppSystem.ValueTuple<AssetReferenceT<Material>, AssetReferenceT<Material>>> hpb = songData._Hpb;
			if (hpb != null)
			{
				Il2CppSystem.Collections.Generic.Dictionary<SongId, Il2CppSystem.ValueTuple<AssetReferenceT<Material>, AssetReferenceT<Material>>>.Enumerator enumerator = hpb.GetEnumerator();
				while (enumerator.MoveNext())
				{
					Il2CppSystem.Collections.Generic.KeyValuePair<SongId, Il2CppSystem.ValueTuple<AssetReferenceT<Material>, AssetReferenceT<Material>>> current = enumerator.Current;
					string id = current.Key.Value.ToString(CultureInfo.InvariantCulture);
					string baseName;
					lock (Gate)
					{
						baseToId.TryGetValue(id, out baseName);
					}
					if (baseName == null)
					{
						continue;
					}
					Il2CppSystem.ValueTuple<AssetReferenceT<Material>, AssetReferenceT<Material>> tuple = current.Value;
					JacketRefs refs2;
					if (!jackets.TryGetValue(baseName, out refs2))
					{
						refs2 = new JacketRefs();
						jackets[baseName] = refs2;
					}
					if (refs2.LargeMaterial == null)
					{
						refs2.LargeMaterial = tuple.Item1;
					}
					if (refs2.SmallMaterial == null)
					{
						refs2.SmallMaterial = tuple.Item2;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Logger?.LogWarning((object)("[Runtime] 读取曲绘材质表失败: " + ex.GetType().Name + ": " + ex.Message));
		}
		if (_packAssets == null || (_packAssets.packToAssets?.Length ?? 0) < 10)
		{
			TryPackAssetsFallback();
		}
		if (_packAssets == null)
		{
			_packAssets = access.PackSelectSceneAssets;
		}
		lock (Gate)
		{
			Jackets.Clear();
			foreach (KeyValuePair<string, JacketRefs> item in jackets)
			{
				Jackets[item.Key] = item.Value;
			}
			BaseToId.Clear();
			foreach (KeyValuePair<string, string> item2 in baseToId)
			{
				BaseToId[item2.Key] = item2.Value;
			}
			_jacketRefCount = jackets.Count;
			try
			{
				_packAssetsCount = _packAssets?.packToAssets?.Length ?? 0;
			}
			catch
			{
				_packAssetsCount = -1;
			}
			Loaded = true;
		}
		_refsSignature = signature;
		if (!_loggedRuntime)
		{
			_loggedRuntime = true;
			int titleCount = 0;
			int artistCount = 0;
			int packNameCount = 0;
			try
			{
				titleCount = access.DynamicStringMapping?.songIdTitleTypeMapping?.Ids?.Count ?? 0;
				artistCount = access.DynamicStringMapping?.songIdArtistTypeMapping?.Ids?.Count ?? 0;
				packNameCount = access.DynamicStringMapping?.packIdTypeMapping?.Ids?.Count ?? 0;
			}
			catch
			{
			}
			bool hasDlc = false;
			try
			{
				hasDlc = access.DynamicStringMapping?.songIdTitleTypeMapping?.Mapping?.ContainsKey(NewSongId(90)) ?? false;
			}
			catch
			{
			}
			int hpbCount = 0;
			try
			{
				hpbCount = songData._Hpb?.Count ?? 0;
			}
			catch
			{
			}
			Plugin.Logger?.LogInfo((object)("[Runtime] 游戏数据：歌曲 " + (songData.allSongInfo?.Length ?? 0) + "，曲绘引用 " + jackets.Count + "（序列化 " + directRefs + "，_Hpb " + hpbCount + "），曲包 " + (access.PackData?.PackInfo?.Length ?? 0) + "，曲名映射 " + titleCount + "，曲师映射 " + artistCount + "，曲包名映射 " + packNameCount + "，选包视觉 " + _packAssetsCount + "，DLC 曲名(90)=" + hasDlc));
		}
	}

	private static SongId NewSongId(ushort value)
	{
		SongId id = default(SongId);
		id.Value = value;
		return id;
	}

	private static JacketRefs BuildJacketRefs(DataAccess access, string baseName)
	{
		SongData songData = access?.SongData;
		if ((UnityEngine.Object)(object)songData == (UnityEngine.Object)null)
		{
			return null;
		}
		string id;
		lock (Gate)
		{
			BaseToId.TryGetValue(baseName, out id);
		}
		if (id == null)
		{
			return null;
		}
		if (songData.songIdJacketMaterials != null)
		{
			for (int i = 0; i < songData.songIdJacketMaterials.Length; i++)
			{
				SongJacketEntry entry = songData.songIdJacketMaterials[i];
				if (entry.SongId.Value.ToString(CultureInfo.InvariantCulture) == id)
				{
					JacketRefs refs = new JacketRefs
					{
						Large = entry.JacketLargeTexture,
						Small = entry.JacketSmallTexture,
						LargeMaterial = entry.JacketLargeMaterial,
						SmallMaterial = entry.JacketSmallMaterial
					};
					lock (Gate)
					{
						Jackets[baseName] = refs;
					}
					return refs;
				}
			}
		}
		if (songData.allSongInfo != null)
		{
			for (int j = 0; j < songData.allSongInfo.Length; j++)
			{
				SongInfo info = songData.allSongInfo[j];
				if (info == null || info.Id.Value.ToString(CultureInfo.InvariantCulture) != id)
				{
					continue;
				}
				AssetReferenceT<Texture2D> large = null;
				AssetReferenceT<Texture2D> small = null;
				try
				{
					SongInfo copy = info;
					large = songData._fcb(ref copy, true);
				}
				catch
				{
				}
				try
				{
					SongInfo copy2 = info;
					small = songData._fcb(ref copy2, false);
				}
				catch
				{
				}
				AssetReferenceT<Material> largeMaterial = null;
				AssetReferenceT<Material> smallMaterial = null;
				try
				{
					SongInfo copy3 = info;
					largeMaterial = songData._ecb(ref copy3, true);
				}
				catch
				{
				}
				try
				{
					SongInfo copy4 = info;
					smallMaterial = songData._ecb(ref copy4, false);
				}
				catch
				{
				}
				if (large != null || small != null || largeMaterial != null || smallMaterial != null)
				{
					JacketRefs refs2 = new JacketRefs
					{
						Large = large ?? small,
						Small = small ?? large,
						LargeMaterial = largeMaterial ?? smallMaterial,
						SmallMaterial = smallMaterial ?? largeMaterial
					};
					lock (Gate)
					{
						Jackets[baseName] = refs2;
					}
					return refs2;
				}
			}
		}
		return null;
	}

	private static Texture2D Readback(Texture2D source, int width, int height)
	{
		RenderTexture rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
		RenderTexture previous = RenderTexture.active;
		Texture2D readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
		try
		{
			Graphics.Blit(source, rt);
			RenderTexture.active = rt;
			readable.ReadPixels(new UnityEngine.Rect(0f, 0f, width, height), 0, 0, false);
			readable.Apply(false, false);
			return readable;
		}
		catch
		{
			UnityEngine.Object.Destroy(readable);
			throw;
		}
		finally
		{
			RenderTexture.active = previous;
			rt.Release();
			UnityEngine.Object.Destroy(rt);
		}
	}

	private static byte[] EncodePng(Texture2D readable)
	{
		Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> png = UnityEngine.ImageConversion.EncodeToPNG(readable);
		ReadOnlySpan<byte> span = png;
		return span.ToArray();
	}

	private static IntPtr ToBitmap(Texture2D source, int width, int height)
	{
		Texture2D readable = Readback(source, width, height);
		try
		{
			Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32> pixels = readable.GetPixels32();
			IntPtr bitmap;
			if (AppearanceRenderer.GdipCreateBitmapFromScan0(width, height, 0, 2498570, IntPtr.Zero, out bitmap) != 0)
			{
				return IntPtr.Zero;
			}
			try
			{
				NativeWindow.Rect rect = new NativeWindow.Rect
				{
					Left = 0,
					Top = 0,
					Right = width,
					Bottom = height
				};
				NativeWindow.BitmapData data;
				if (NativeWindow.GdipBitmapLockBits(bitmap, ref rect, 1, 2498570, out data) != 0)
				{
					AppearanceRenderer.DisposeBitmap(bitmap);
					return IntPtr.Zero;
				}
				try
				{
					byte[] row = new byte[width * 4];
					for (int y = 0; y < height; y++)
					{
						int srcRow = height - 1 - y;
						int srcBase = srcRow * width;
						for (int x = 0; x < width; x++)
						{
							Color32 c = pixels[srcBase + x];
							int o = x * 4;
							row[o] = c.b;
							row[o + 1] = c.g;
							row[o + 2] = c.r;
							row[o + 3] = c.a;
						}
						Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
					}
				}
				finally
				{
					NativeWindow.GdipBitmapUnlockBits(bitmap, ref data);
				}
				return bitmap;
			}
			catch
			{
				AppearanceRenderer.DisposeBitmap(bitmap);
				throw;
			}
		}
		finally
		{
			UnityEngine.Object.Destroy(readable);
		}
	}

	private static Request Enqueue(string key, bool wantPng)
	{
		Touch();
		Request request = new Request
		{
			Key = key,
			WantPng = wantPng
		};
		Pending.Enqueue(request);
		return request;
	}

	private static void Wait(Request request)
	{
		if (Thread.CurrentThread.ManagedThreadId == _mainThreadId)
		{
			// Called on the main thread outside the bridge loop (should be rare).
			DataAccess access = _l._qI._gOb?._pAb();
			Process(request, access);
			request.Done.Set();
			return;
		}
		if (!request.Done.Wait(30000))
		{
			request.Cancelled = true;
			Plugin.Logger?.LogWarning((object)("[Runtime] 图片读取超时：" + request.Key));
		}
	}

	internal static bool TryResolve(string key, out IntPtr bitmap, out bool owned)
	{
		bitmap = IntPtr.Zero;
		owned = false;
		if (string.IsNullOrEmpty(key) || !key.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		Request request = Enqueue(key, wantPng: false);
		Wait(request);
		bitmap = request.Bitmap;
		owned = request.Transient && bitmap != IntPtr.Zero;
		return true;
	}

	internal static byte[] GetPng(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return null;
		}
		Request request = Enqueue(key, wantPng: true);
		Wait(request);
		return request.Png;
	}

	internal static string NormalizeAssetPath(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return path;
		}
		// DrawImage callers pass absolute paths produced by AppearanceStore.SafePath(...).
		// Convert known game-backed locations back to their logical keys; custom files stay on disk.
		string root = AppearanceStore.Root;
		if (!string.IsNullOrEmpty(root) && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
		{
			path = path.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
		}
		if (path.StartsWith("jacket/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
		{
			string baseName = path.Substring(7, path.Length - 7 - 4);
			return "game:jacket:small:" + baseName;
		}
		if (path.StartsWith("appearance/builtin/packs/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
		{
			string file = path.Substring("appearance/builtin/packs/".Length);
			file = file.Substring(0, file.Length - 4);
			if (file.EndsWith("-full", StringComparison.OrdinalIgnoreCase))
			{
				return "game:pack:" + file.Substring(0, file.Length - 5) + ":background";
			}
			if (file.EndsWith("-complete", StringComparison.OrdinalIgnoreCase))
			{
				return "game:pack:" + file.Substring(0, file.Length - 9) + ":completed";
			}
			return "game:pack:" + file + ":cover";
		}
		return path;
	}

	internal static bool TryTrim(long now)
	{
		if (Volatile.Read(ref _trimmedSinceTouch) != 0)
		{
			return false;
		}
		if (now - Interlocked.Read(ref _lastTrim) < 1000)
		{
			return false;
		}
		if (now - LastActivity < 60000)
		{
			return false;
		}
		if (Volatile.Read(ref _renderBusy) != 0 || !Pending.IsEmpty || InFlights.Count != 0)
		{
			return false;
		}
		if (PresentationState.Gameplay || DesktopOverlay.IsVisible || AppearanceHost.EditorOpen)
		{
			// Never trim on the main thread during gameplay: disposing GDI+ fonts can block for
			// hundreds of milliseconds. Defer until the overlay is hidden and the game is idle
			// outside gameplay with the editor closed.
			return false;
		}
		Interlocked.Exchange(ref _trimmedSinceTouch, 1);
		bool hadRuntimeCache = CacheCount != 0 || PngCacheCount != 0;
		Interlocked.Exchange(ref _lastTrim, now);
		long trimStart = Stopwatch.GetTimestamp();
		ClearCaches();
		AppearanceRenderer.TrimIdleCaches();
		long trimMs = (long)((Stopwatch.GetTimestamp() - trimStart) * 1000.0 / Stopwatch.Frequency);
		if (trimMs >= 100)
		{
			Plugin.Logger?.LogInfo((object)("[Runtime] 空闲裁剪耗时 " + trimMs + " ms"));
		}
		if (hadRuntimeCache)
		{
			Plugin.Logger?.LogInfo((object)"[Runtime] 空闲 60 秒且浮窗隐藏/编辑器关闭，已卸载运行时图片缓存");
		}
		return true;
	}

	internal static int PngCacheCount { get { lock (Gate) { return PngCache.Count; } } }
}

/// <summary>Unity main-thread pump for runtime game data and image requests.</summary>
public sealed class RuntimeGameBridge : MonoBehaviour
{
	private long _nextRefresh;
	private long _nextTrim;
	private bool _initialized;
	private bool _wasGameplay;
	private DataAccess _access;

	public RuntimeGameBridge(IntPtr pointer)
		: base(pointer)
	{
	}

	public void Update()
	{
		try
		{
			long now = Environment.TickCount64;
			if (!_initialized)
			{
				_initialized = true;
				Plugin.Logger?.LogInfo((object)"[Runtime] 运行时游戏资源桥已启动（主线程）");
			}
			bool gameplay = PresentationState.Gameplay;
			if (_wasGameplay && !gameplay)
			{
				// Leaving gameplay restarts the idle timer so a deferred trim does not hit the
				// main thread right as the results screen appears.
				RuntimeGameImages.Touch();
			}
			_wasGameplay = gameplay;
			if (now >= _nextRefresh)
			{
				_nextRefresh = now + 1000;
				long refreshStart = Stopwatch.GetTimestamp();
				_l._qI qI = _l._qI._gOb;
				_access = qI?._pAb();
				if (_access != null)
				{
					RuntimeGameData.Refresh(_access);
				}
				LogSlow("数据刷新", refreshStart);
			}
			long serviceStart = Stopwatch.GetTimestamp();
			RuntimeGameImages.Service(_access);
			LogSlow("图片/引用服务", serviceStart);
			if (now >= _nextTrim)
			{
				_nextTrim = now + 1000;
				RuntimeGameImages.TryTrim(now);
			}
		}
		catch (Exception ex)
		{
			if (DateTime.UtcNow >= _nextWarning)
			{
				_nextWarning = DateTime.UtcNow.AddSeconds(10.0);
				Plugin.Logger?.LogWarning((object)("[Runtime] 资源桥异常：" + ex.GetType().Name + ": " + ex.Message));
			}
		}
	}

	private static void LogSlow(string what, long start)
	{
		long ms = (long)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
		if (ms >= 100)
		{
			Plugin.Logger?.LogInfo((object)("[Runtime] 主线程 " + what + " 耗时 " + ms + " ms"));
		}
	}

	private DateTime _nextWarning;
}
