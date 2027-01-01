# 从源码构建 EdgeFlow

使用 Windows x64、PowerShell 7、.NET 8 SDK、JDK 17、Android SDK Platform 35 和 Build Tools 35.0.0。将 `JAVA_HOME` 指向 JDK 安装目录，`ANDROID_HOME` 指向 Android SDK 根目录。

在仓库根目录执行以下命令。

```powershell
./build.ps1
./test.ps1
./package.ps1
```

构建结果位于 `release/0.3.0/`。可单独执行 `./build.ps1 -WindowsOnly` 或 `./build.ps1 -AndroidOnly`。完整测试和打包需要两端都已构建。也可以用 `-Jdk` 和 `-Sdk` 指定本机路径。

## 代码结构

| 路径 | 用途 |
| --- | --- |
| desktop/Program.cs | WinForms 布局、托盘、二维码和配对流程 |
| desktop/Pointer.cs | Windows Raw Input、边界判断、鼠标接管和返回 |
| desktop/Network.cs | TLS、邀请、会话和移动消息合并 |
| desktop/ConnectionHelp.cs | 网络诊断与可选的定向防火墙规则 |
| android/src/cn/edgeflow/pointer/ | Android 应用、扫码、会话、光标和手势队列 |
| tests/ | Java 与 .NET 联调、手势队列测试 |

## 依赖、签名和测试

构建脚本会调用 `dependencies.ps1`，从 Maven Central 和 NuGet 下载指定版本的 ZXing Core 与 QRCoder 并核对 SHA-256。首次发布 .NET 单文件程序也需要访问 NuGet。请勿提交下载缓存。

Android 使用 aapt2、javac、D8、zipalign 和 apksigner。首次构建会在当前 Windows 用户目录的 `.android/edgeflow/` 下创建本地签名资料。密码文件通过当前用户的 DPAPI 保护。请妥善备份签名资料，不要上传到仓库或附到问题报告。自行生成的密钥无法覆盖安装由另一密钥签名的 APK。

自动测试只在回环地址使用 TCP 42786、42787。请确保测试时这些端口可用。测试检查防火墙规则对象的作用范围，不写入系统规则。可用以下步骤进行真机复测。

- 在各个边缘测试进入和自然返回，检查底边、角落、拖动保护和紧急返回。
- 在普通应用中测试短触、连续点击、滚轮、长按、右键返回和拖动。
- 分别测试普通网络和手机热点，检查息屏、解锁、短时断网、旋转和停止连接。
- 分别记录手机与平板型号、系统版本、延迟和误触情况。请隐去可识别个人或网络的信息。
