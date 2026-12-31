using System;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace FrozenRA;

public sealed class InGameRatingOverlay : MonoBehaviour
{
	private Texture2D _texture;

	private GUIStyle _style;

	private GUIStyleState _normal;

	private int _width;

	private int _height;

	private bool _suspended;

	private DateTime _nextErrorLog;

	public InGameRatingOverlay(IntPtr pointer)
		: base(pointer)
	{
	}

	public void Awake()
	{
		GameOverlayBridge.SetAvailable(value: true);
	}

	public unsafe void Update()
	{
		//IL_0089: Unknown result type (might be due to invalid IL or missing references)
		//IL_0093: Expected Obj, but got Unknown
		//IL_00d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e3: Expected Obj, but got Unknown
		if (PresentationState.Gameplay)
		{
			if (!_suspended)
			{
				_suspended = true;
				GameOverlayBridge.Reset();
				ReleaseTexture();
			}
			return;
		}
		_suspended = false;
		if (!GameOverlayBridge.Enabled)
		{
			GameOverlayBridge.Reset();
			ReleaseTexture();
			return;
		}
		GameOverlayBridge.Frame frame = GameOverlayBridge.TakeFrame();
		if (frame == null)
		{
			return;
		}
		try
		{
			if ((UnityEngine.Object)(object)_texture == (UnityEngine.Object)null || _width != frame.Width || _height != frame.Height)
			{
				ReleaseTexture();
				_texture = new Texture2D(frame.Width, frame.Height, (TextureFormat)4, false);
				((UnityEngine.Object)_texture).hideFlags = (HideFlags)61;
				((Texture)_texture).filterMode = (FilterMode)1;
				((Texture)_texture).wrapMode = (TextureWrapMode)1;
				_width = frame.Width;
				_height = frame.Height;
				if (_style == null)
				{
					_style = new GUIStyle();
				}
				if (_normal == null)
				{
					_normal = _style.normal;
				}
				_normal.background = _texture;
			}
			fixed (byte* rgba = frame.Rgba)
			{
				_texture.LoadRawTextureData((IntPtr)rgba, frame.Rgba.Length);
			}
			_texture.Apply(false, false);
		}
		catch (Exception ex)
		{
			GameOverlayBridge.SetReady(value: false);
			ReleaseTexture();
			LogError(ex);
		}
		finally
		{
			frame.Dispose();
		}
	}

	public void OnGUI()
	{
		//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_002e: Invalid comparison between Unknown and I4
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0085: Unknown result type (might be due to invalid IL or missing references)
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		if (PresentationState.Gameplay || !GameOverlayBridge.Enabled || (UnityEngine.Object)(object)_texture == (UnityEngine.Object)null)
		{
			return;
		}
		Event current = Event.current;
		if (current == null || (int)current.type != 7)
		{
			return;
		}
		GameOverlayBridge.Pose pose = GameOverlayBridge.GetPose();
		if (!pose.Map(Screen.width, Screen.height, out var x, out var y, out var width, out var height))
		{
			return;
		}
		Color color = GUI.color;
		int depth = GUI.depth;
		try
		{
			GUI.depth = -9000;
			GUI.color = new Color(1f, 1f, 1f, pose.Alpha);
			_style.Draw(new Rect(x, y, width, height), GUIContent.none, false, false, false, false);
			GameOverlayBridge.SetReady(value: true);
		}
		catch (Exception ex)
		{
			GameOverlayBridge.SetReady(value: false);
			LogError(ex);
		}
		finally
		{
			GUI.color = color;
			GUI.depth = depth;
		}
	}

	[HideFromIl2Cpp]
	private void ReleaseTexture()
	{
		if (!((UnityEngine.Object)(object)_texture == (UnityEngine.Object)null))
		{
			if (_normal != null)
			{
				_normal.background = null;
			}
			UnityEngine.Object.Destroy((UnityEngine.Object)(object)_texture);
			_texture = null;
			_width = (_height = 0);
		}
	}

	[HideFromIl2Cpp]
	private void LogError(Exception ex)
	{
		if (!(DateTime.UtcNow < _nextErrorLog))
		{
			_nextErrorLog = DateTime.UtcNow.AddSeconds(5.0);
			Plugin.Logger.LogWarning((object)("[Appearance] 游戏内 PTT 绘制暂时失败，继续使用独立浮层: " + ex.Message));
		}
	}

	public void OnDestroy()
	{
		GameOverlayBridge.SetAvailable(value: false);
		ReleaseTexture();
	}
}
