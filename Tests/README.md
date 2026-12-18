# 安装回归测试

使用独立的 Unity 2022.3.22f1 空白世界工程，安装 Worlds SDK、ProTV 和本次配套的两个包。将本目录 `Editor` 下的 C# 脚本复制到测试工程的 `Assets/Editor`。测试会创建三台播放器和两个场景，请在新的测试工程中运行。

1. 使用 Unity 批处理参数 `-batchmode -nographics -quit -projectPath <工程路径> -executeMethod InstallTests.Run -logFile <编辑器日志>`。检查退出码为 0，日志包含 `TEST_SUCCESS`。
2. 在同一工程中使用 `-batchmode -nographics -projectPath <工程路径> -executeMethod CheckPlayback.Run -logFile <运行日志>`。保持 ClientSim 启用，由脚本在退出运行模式后结束 Unity。检查三组 `TEST_RUNTIME`、`TEST_DIRECT` 结果和 `TEST_RUNTIME_OK`。
3. 在同一工程中使用 `-batchmode -projectPath <工程路径> -executeMethod CheckReplay.Run -logFile <重播日志>`。这一步使用 Unity 视频解码器和 Timeline 包自带的 `Unity Animated Genart 2020.mp4`，需要图形设备。检查 `REPLAY_OK` 和退出码 0。测试会主动触发三次 `PlayerError`，验证最后一项保留、原生重载、点播人和标题、移除、失败后新增下一首及已有下一首时的 3 秒等待。同时检查输入框空闲、编辑、草稿和提交后的图标与文字状态。

编辑器测试覆盖两种安装顺序、一键安装、重复执行、撤销、独立舞台、多台播放器、接口更新、旧版译文修复和保存重开。ClientSim 检查启动后的主副输入框、队列前缀和五行译文引用，再分别验证回车事件、副输入框残留前缀和原生控件直接播放。测试使用回环地址，检查直链当前行、等待行、重复回调、解析标题状态和自定义标题，不依赖外部媒体。
