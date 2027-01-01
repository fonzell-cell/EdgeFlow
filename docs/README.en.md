# EdgeFlow

Share a Windows mouse with up to three Android phones or tablets over a local network. Move through the left, top or right edge of your monitor to control the device placed there. Move back through the edge facing your PC to return. Each device keeps its own screen and apps. The keyboard stays on Windows.

[Download v0.3.0](https://github.com/fonzell-cell/EdgeFlow/releases/tag/v0.3.0) · [中文说明](../README.md) · [MIT license](../LICENSE)

![Device layout with an example network address](windows.png)

## Quick start

1. Download the ZIP from the release page. Run EdgeFlow.exe on Windows x64 with the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) and one monitor. Install the APK on Android 8 or newer. The interface is currently in Chinese.
2. Enable the EdgeFlow accessibility service and allow connection notifications. The service displays the pointer, sends touch gestures and performs Back. Only pair a computer you trust. No root or USB debugging is required.
3. Choose the PC network adapter and a connection mode. Use **普通连接** on a shared LAN. If your PC is connected to the phone's own hotspot, choose **手机热点直连** so the PC initiates the connection to that phone.
4. Select an empty slot and scan the QR code with **扫码配对**. Verify the computer fingerprint and the six-character code on both screens before approving. Normal mode also supports manual pairing without the camera.
5. Push the pointer through the middle of the chosen edge. Left-click to tap, drag to swipe, scroll with the wheel and right-click for Back. **Ctrl + Alt + F12** returns control to Windows. The desktop window displays the fallback shortcut if needed.

The mobile notification lets you stop the session. Screen lock suspends control. The app attempts to reconnect after wake, but Android background restrictions can interrupt the session. The bottom edge is reserved for the taskbar. Screen mirroring, keyboard forwarding, clipboard sync and file transfers are outside this release.

## Security and limitations

Use a trusted LAN and keep your firewall enabled. Normal mode uses TCP 42786 on the PC. Hotspot mode uses TCP 42787 on the phone while waiting for the PC. Connections use TLS with certificate pinning. There is no cloud relay. A paired PC can operate other apps, so pause control before sensitive actions. Keep pairing codes and network addresses out of public reports.

This is a test release. The Windows executable is unsigned. Automated loopback and gesture tests do not establish compatibility with every device. For builds, use PowerShell 7 on Windows with the .NET 8 SDK, JDK 17 and Android SDK 35 with Build Tools 35.0.0. Set JAVA_HOME and ANDROID_HOME, then run `./build.ps1`, `./test.ps1` and `./package.ps1`. See [build notes](BUILD.md) and [third-party licenses](../vendor).
