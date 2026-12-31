# FrozenRA — In Falsus 1.5.0 适配（非原作者分发）

**非原作者个人适配版**，基于 SkyFrozen 的 `FrozenRA 1.2.1` 并适配至 `In Falsus 1.5.0（当前针对 1.5.0b）`的 BepInEx 6 (IL2CPP) Mod。

> 说明：仓库中的源码来自对 1.2.1 发布 DLL 的反编译与 1.5.0b 适配，功能主体沿用原 Mod；本适配只改了运行时绑定与资源读取方式。

**Repository description (EN):** Unofficial FrozenRA adaptation for In Falsus 1.5.0b (BepInEx 6 IL2CPP): read-only PTT rating and Best 30 for reference only, persistent collectibles, completion tables, play records, and customizable in-game PTT bar and B30 layouts.

**仓库简介（中文）：** 非官方的 FrozenRA 适配版（In Falsus 1.5.0b / BepInEx 6 IL2CPP）：只读 PTT 评级与 Best 30（仅供参考）、永久收藏品、完成表、游玩记录，以及可自定义的游戏内 PTT 顶栏与 B30 布局。

## 注意事项及免责声明
> 本 Mod 提供的 Rating (Potencial, PTT) 、Best 30 成绩表仅供参考或娱乐用，不一定能够准确反应玩家水平。且与其他 Rating Mod 所提供的数据不一定完全一致。
> 请勿拿本 Mod 生成的 B30 表或者 Rating (PTT) 去对其他玩家进行恶意行为（包括但不限于成绩霸）
> 本 Mod 的原作者及维护者（贡献者）均与 Lowiro Limitied 及《In Falsus》相关的任何个人、公司或实体均无任何隶属、合作、赞助、认可、授权或其他关联关系。本仓库不包含任何游戏本体、谱面或解包资源，相关权利归原权利人所有。
> 本项目已经 `SkyFrozen`（原作者）授权进行修改、再适配、以 `MIT` 协议进行开源。

## 功能概览

- **成绩校验与 PTT / B30**：只读读取存档内的成绩，校验谱面数据并计算仅供参考的 PTT 与 B30。
- **游戏内 PTT 顶栏与桌面浮层**：游戏内显示 PTT 顶栏（可隐藏）；编辑器内可切换「游戏内截图包含 PTT」——开启时在游戏画面内绘制，关闭时改用桌面浮层（外部录屏方式可能会捕捉到桌面浮层）。
- **外观编辑器**：基于浏览器的外观编辑器，支持游戏内 PTT 与 B30 图片两套独立布局、背景/人物插图/字体、裁剪、透明度、镜像与配色。
- **B30 与完成表导出**：导出单张 B30（含 OVER FLOW 的第 31–39 名）与完成表；可选有/无曲绘导出，重复文件名自动加序号，不会覆盖旧图。
- **游玩记录与持久性收藏**：逐谱面历史最佳、永久最佳单局、永久收藏品（乐曲称号与曲包背景）。

## 默认快捷键

| 按键 | 作用 |
| --- | --- |
| `F5` | 打开外观与游玩记录编辑器（已打开则前置窗口） |
| `F6` | 显示/隐藏游戏内 PTT 顶栏 |
| `F7` | 按当前保存的选项导出 B30 图片 |

按键可在编辑器内改绑（Ctrl/Alt/Shift 组合）；仅当游戏窗口在前台时响应。

## 桌面浮层开关在哪

桌面浮层没有单独的开关，它由「游戏内 PTT」模式下的复选框控制：

1. 按 `F5` 打开外观编辑器；
2. 顶部切到 **游戏内 PTT**（如果当前在「B30 图片」或游玩记录/收藏品页，这些选项是隐藏的）；
3. 展开底部的 **「画布与整体位置」** 折叠区；
4. 找到 **「游戏内截图包含 PTT」**（默认未勾选）：
   - **未勾选**：屏幕仍显示 PTT，但改由桌面浮层绘制（独立的分层窗口，跟随游戏窗口、不抢焦点、鼠标穿透），游戏内截图不包含它；外部录屏可能捕捉到。
   - **勾选**：PTT 改由游戏内绘制，截图会包含它。

## 构建

### 环境要求

- Windows x64（或其他兼容的环境，例如 Wine）
- BepinEx 6 (IL2CPP)，版本号大于或等于 `6.0.794`
- .NET SDK（项目目标框架 `net6.0`，使用 C# 14 语法，需要较新的 SDK）

### 命令

```powershell
.\build.cmd -GameDir "D:\Steam\steamapps\common\In Falsus"
```

`build.cmd` 只构建，不安装。产物位于 `src\FrozenRA\bin\Debug\net6.0\FrozenRA.dll`（含同目录的 `Defaults\`）。

也可以直接调用 MSBuild：

```powershell
dotnet build src\FrozenRA\FrozenRA.csproj -c Debug -p:GameDir="D:\Steam\steamapps\common\In Falsus"
```

> `build.cmd`、`src\FrozenRA\FrozenRA.csproj` 和 `tools\Check-FrozenRa150Bindings.ps1` 当前带有原开发机的默认 `GameDir` 路径；在其它机器上请显式传入 `-GameDir` / `-p:GameDir=`。

### 离线绑定检查

```powershell
pwsh -NoProfile -File tools\Check-FrozenRa150Bindings.ps1 -Root . -GameDir "D:\Steam\steamapps\common\In Falsus"
```

检查内容：构建产物引用的游戏类型/成员是否都能在 1.5.0 interop 中解析、预期的 1.5.0 符号重映射是否生效、是否残留 1.4.x 旧符号、内嵌编辑器资源是否存在、以及是否误用了 Unity 6000.6 已废弃的 `SceneHandle`/`EntityId` 隐式转换。脚本纯元数据检查，不启动游戏。当前 1.5.0b 基线下结果为 `RESULT: PASS`。

## 安装

1. 关闭游戏。
2. 将构建产物 `FrozenRA.dll` 和整个 `Defaults\` 目录复制到配置档的 `BepInEx\plugins\SkyFrozen-FrozenRA\` 下：

   ```
   BepInEx\plugins\SkyFrozen-FrozenRA\
     FrozenRA.dll
     Defaults\
   ```

3. 从 r2modman 启动该配置档（不要直接启动真实游戏目录的 exe）。

运行后配置与数据保存在 `BepInEx\config\FrozenRA\`：`const.json`（定数表）、`appearance\theme.json`（外观/按键/导出目录）、`appearance\assets\`（导入的图片与字体），以及 `scores-data.json`、`play-best.json`、`play-history.json`、`collectibles.json` 等成绩与收藏档案。删除插件目录即可停用；配置档数据不会被自动清理。

> 不要与旧版 FrozenRA 同时安装（相同 GUID `com.frozen.frozenra`）。

## 运行时资源读取

自本适配版本起，官方曲名、曲师、曲包名、曲绘与曲包封面改为**运行时从本机游戏对象读取**，不会随仓库或插件包分发官方曲绘/文本资源：

- 曲名、曲师、曲包名来自 `DataAccess.SongData`、`PackData`、`DynamicStringMapping`。
- 曲绘优先用游戏自身的 `SongData._fcb(ref SongInfo, bool)`；若取不到，回退到 `_Hpb` 中由 `_ecb` 解析出的曲绘材质（`mainTexture`）。
- 曲包封面来自 `PackSelectSceneAssets` 的材质贴图；运行时基础表 8 项，切到选包场景后通过 `Resources.FindObjectsOfTypeAll<PackSelectSceneAssets>()` 扫描到 10 项的完整视觉表（DLC 8/9）。
- 图片经 `Graphics.Blit` → `RenderTexture` → `ReadPixels` → `GetPixels32` → GDI+ 内存位图转换，**不写盘**；读取失败时回退到原创占位图（`pack-placeholder.png`、`frozenra-art.png`）。
- `const.json` 仍随包提供，因为小数定数不在游戏运行时数据中。

## 默认资源与许可

- 仓库 `src\FrozenRA\Defaults\` 共 19 个文件：`seed.json` 资源清单，以及其中列出的 **18 个原创/OFL 资源文件**：
  - 原创图像：`b30-scene.png`、`b30-grid.png`、`b30-triangles.png`、`frozenra-art.png`、`pack-placeholder.png`
  - 原创默认配置：`appearance/theme.json`、`const.json`、`constant-source.json`
  - 字体与许可：Oxanium Bold、Orbitron Bold、Rajdhani Bold、FrozenRA Completion Seal（Yuji Mai 子集），各附 SIL OFL 1.1 文本与来源说明
- 仓库**不包含**任何官方曲绘、曲包封面或官方曲名/曲师数据。
- 项目许可：MIT，见 `LICENSE`（版权归 SkyFrozen 与 OV3RWR1T3_ 所有）。

## 已知限制

- 当前仅适配 **In Falsus 1.5.0b** 与其 BepInEx interop（BepinEx `6.0.794`）；其它游戏版本不保证可用。
- 曲包视觉表在启动时为基础 8 项；切换到选包场景后才会扫描到完整 10 项（DLC 8/9 封面在此之前可能使用占位图）。
- 60 秒空闲卸载缓存逻辑已接入（无渲染/请求、浮窗隐藏、编辑器关闭时清理运行时图片缓存），但**尚未有实机日志证据**（已验收的实机会话与 Live 真实目录运行均未覆盖 60 秒空闲）。
- 未提供自动化测试工程；离线检查仅覆盖程序集绑定与资源完整性。
- 曲名/曲师/曲包名以游戏运行时数据为准，不再使用旧版内置的 `catalog.json` / `song-localization.json` / `song-packs.json`。

## 致谢

- SkyFrozen：FrozenRA 的作者，给予授权进行修改、适配、开源。
- Atres：早期评级模组 v0.4.0 的思路与历史 MIT 许可。
- BepInEx、Il2CppInterop，以及 Oxanium / Orbitron / Rajdhani / Yuji Mai 字体作者（SIL OFL 1.1）。
- In Falsus 的游戏曲绘、封面与歌曲资料归其各自权利人所有。
