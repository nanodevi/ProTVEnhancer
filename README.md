# ProTV Enhancer

为单台 ProTV 添加 20 项点播队列、中文标题和播放超时恢复。支持显示点播人、分页、移除、跳过和播放失败处理。放入已配置的 SleepMusicPlayer 纯舞台后，安装器还会连接媒体标题、歌词、封面和弹幕开关。

## 安装

1. 在 VCC 或 ALCOM 中添加 [幻梦幻不梦蝶的统一源](https://nanodevi.github.io/vpm/) 和 [ArchiTech 的 ProTV 源](https://vpm.techanon.dev/index.json)。安装源地址分别是 `https://nanodevi.github.io/vpm/index.json` 和 `https://vpm.techanon.dev/index.json`。
2. 在世界项目中安装 **ProTV Enhancer**。1.0.0 按 ProTV `3.0.0-beta.29.4` 的控件结构开发，依赖 SleepMusicPlayer 1.2.x 或更高的 1.x 版本。安装包不含 ProTV 源码。
3. 将 ProTV 自带的 `Simple (ProTV)` 放进场景。可选步骤是在播放器下放置一个已配置的 SleepMusicPlayer 纯舞台，先绑定播放组件并配置音乐接口、输入前缀和弹幕。
4. 选中这台播放器，执行 **工具 → 幻梦幻不梦蝶 → ProTV 增强 → 检查并安装控制台**。队列默认位于控制条下方，可手动调整。重复执行会复用同一套组件。

每次只处理选中的一台播放器。需要一个已绑定的 V2 MediaControls，不能与其他队列同时接管输入。安装前请保存场景，安装后可通过 Unity 的撤销操作还原。自定义控制栏的事件和布局可能需要单独适配。

纯 ProTV 使用方式不需要在场景中放入歌词舞台。SleepMusicPlayer 仍是编译依赖。安装器不会创建房间、修改灯光或设置外部服务地址。

## 开发

包目录为 `Packages/com.nanodevi.protv-enhancer`。已有场景通过脚本 GUID 绑定，原有运行时类名保持不变。请勿与旧版同名脚本重复安装。

更新版本号、下载地址和更新日志后，从仓库根目录运行 `python scripts/build_vpm.py`，将生成的 ZIP、SHA-256 校验文件和包内的 `package.json` 附到对应的 GitHub Release。在 [vpm](https://github.com/nanodevi/vpm) 中更新统一源。
