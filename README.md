# ProTV Enhancer

为单台 ProTV 添加 20 项点播队列、中文标题和播放超时恢复。支持显示点播人、分页、移除、跳过和播放失败处理。放入已配置的 SleepMusicPlayer 纯舞台后，安装器还会连接媒体标题、歌词、封面和弹幕开关。

## 安装

1. 在 VCC 或 ALCOM 中添加 [幻梦幻不梦蝶的统一源](https://nanodevi.github.io/vpm/) 和 [ArchiTech 的 ProTV 源](https://vpm.techanon.dev/index.json)。安装源地址分别是 `https://nanodevi.github.io/vpm/index.json` 和 `https://vpm.techanon.dev/index.json`。
2. 在世界项目中安装 **ProTV Enhancer**。1.0.2 按 ProTV `3.0.0-beta.29.4` 的控件结构开发，依赖 SleepMusicPlayer 1.2.1 或更高的 1.x 版本。安装包不含 ProTV 源码。
3. 把 `Simple (ProTV)` 拖进场景并选中。使用 **Tools → 幻梦幻不梦蝶 → ProTV 增强 → 一键安装控制台与 SleepMusic**。安装器会复用现有舞台，也能找到同场景中明确绑定给这台 ProTV 的独立舞台。没有舞台时会创建纯歌词舞台并适配屏幕。
4. 在自动打开的设置窗口里选用默认接口，或填写自己的 API 基础域名和路径。使用 `/play?url=` 接口时，可以点击对应的直链和封面模板按钮。检查预览后点击 **一键替换并同步到场景**，保存场景。

只需要队列和播放恢复时，使用同一菜单下的 **检查并安装控制台**。之后把纯舞台绑定给这台 ProTV 即可连接队列。也可以先绑定舞台再安装增强。

**升级现有播放器**时，选中原 ProTV 执行一次检查安装即可修复输入框、切歌事件和译文引用。修改接口后，主输入框默认值、队列及舞台前缀会一起更新。已有的完整链接会保留。进入运行模式后可确认主输入框前缀与设置窗口的预览一致。

每次只处理选中的一台播放器。需要一个已绑定的 V2 MediaControls，不能与其他队列同时接管输入。安装前请保存场景，安装后可通过 Unity 的撤销操作还原。自定义控制栏的事件和布局可能需要单独适配。

纯 ProTV 使用方式不需要在场景中放入歌词舞台。SleepMusicPlayer 仍是编译依赖。安装器不会创建房间、修改灯光或设置外部服务地址。

## 点播

在主输入框中全选并覆盖预填前缀，粘贴完整的媒体直链，按回车或点击发送即可排队。需要解析时，保留前缀并在其后粘贴原始链接。队列优先显示标题，直链没有标题时显示链接。过长的链接会在中间省略，播放器使用完整地址。

## 开发

包目录为 `Packages/com.nanodevi.protv-enhancer`。已有场景通过脚本 GUID 绑定，原有运行时类名保持不变。请勿与旧版同名脚本重复安装。

更新版本号、下载地址和更新日志后，从仓库根目录运行 `python scripts/build_vpm.py`，将生成的 ZIP、SHA-256 校验文件和包内的 `package.json` 附到对应的 GitHub Release。在 [vpm](https://github.com/nanodevi/vpm) 中更新统一源。
