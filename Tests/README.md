# 安装回归测试

使用独立的 Unity 2022.3.22f1 空白世界工程，安装 Worlds SDK、ProTV 和本次配套的两个包。将本目录的两个 C# 脚本复制到测试工程的 `Assets/Editor`。测试会创建三台播放器和两个场景，请在新的测试工程中运行。

1. 使用 Unity 批处理参数 `-batchmode -nographics -quit -projectPath <工程路径> -executeMethod InstallTests.Run -logFile <编辑器日志>`。检查退出码为 0，日志包含 `TEST_SUCCESS`。
2. 在同一工程中使用 `-batchmode -nographics -projectPath <工程路径> -executeMethod CheckPlayback.Run -logFile <运行日志>`。保持 ClientSim 启用，由脚本在退出运行模式后结束 Unity。检查三组 `TEST_RUNTIME`、`TEST_DIRECT` 结果和 `TEST_RUNTIME_OK`。

编辑器测试覆盖两种安装顺序、一键安装、重复执行、撤销、独立舞台、多台播放器、接口更新、旧版译文修复和保存重开。ClientSim 检查启动后的主副输入框、队列前缀和五行译文引用，再分别验证回车事件、副输入框残留前缀和原生控件直接播放。测试使用回环地址，检查直链当前行、等待行、重复回调、解析标题状态和自定义标题，不依赖外部媒体。
