# AudioCut 单文件便携版

分发时只需发送 `release\AudioCut.exe`。运行目标为 Windows 10 22H2 和 Windows 11 x64，使用系统的 [.NET Framework 4.x](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server) 和 WinForms。可离线使用，无需安装开发工具、FFmpeg 或额外的 VC++ 运行库。当前构建没有数字签名。

- 支持打开、拖放、自动播放、裁剪、淡入淡出、右键九种曲线、浅色与深色主题，保存时默认同目录、原名加 `_edit`、与源扩展名一致。
- 窗口圆角采用逐像素透明度，最大化时铺满工作区。双击顶部可最大化或还原，按住四角可调整窗口大小。
- WAV、MP3、FLAC、OGG Vorbis、Opus 和 AIFF 使用内置的 libsndfile。M4A 和 AAC 使用 Windows Media Foundation，Windows N 版可能需要[媒体功能包](https://support.microsoft.com/en-us/windows/experience/platform-variants/media-feature-pack-for-windows-n)。M4A 输出采用 AAC。编辑后会重新编码，有损格式可能存在编码延迟或尾部填充。
- 元数据开关适用于标题、表演者、专辑、年份和曲目等常见字段。MP3、FLAC、M4A 和 AIFF 还会尝试写入封面。目标格式不支持的字段可能丢失。便携版不包含 NCM、章节重写、ALAC 输出及原版的诊断工具。
- 快捷键为 Ctrl+O 打开、Ctrl+S 保存、Ctrl+E 切换编辑、空格播放或暂停、Home 回到选区起点、左右方向键跳转 5 秒、F1 查看第三方组件和许可。
- 运行时在用户临时目录释放约 2.5 MB 的原生 DLL。每个文件打开后先解码再播放，使用临时浮点 PCM 缓存，48 kHz 立体声约 23 MB/分钟。关闭文件后释放缓存，正常退出时移除 DLL。编辑和播放共用同一份 PCM，监听音量不影响导出。

## 系统内录

点击「内录」或在窗口内按 Ctrl+R，可录下当前 Windows 默认输出设备上的网页、播放器等应用混音。录制期间可查看设备、计时和实时波形。再次按 Ctrl+R 或点击「停止」，原始录音自动写入系统音乐目录的 AudioCut\Recordings 子目录，并打开编辑界面。详见[使用说明](../README.md#系统内录)。

便携版通过内置 NAudio 访问 WASAPI 回环，使用设备的共享混音格式，保存为 32 位浮点 WAV。无需启用麦克风或额外安装驱动。

## 从选区拖出 WAV

进入编辑模式，用鼠标左键按住选区内的波形，把它拖到文件夹或支持文件拖入的 DAW 轨道上。看到可放置光标后松开，按 Esc 可以取消拖放。单击仍会定位播放，拖动四角仍用于裁剪和淡化。

拖出会应用裁剪和淡化，保留采样率与声道数，忽略监听音量和元数据。文件自动命名为 `原名_00m02s500-00m07s000.wav`，重名时追加 `_02`、`_03` 等序号，无需打开保存窗口。成功拖出的 WAV 保留在系统音乐目录下的 `AudioCut\Clips`。如果 DAW 引用这个路径，请先让工程复制媒体文件，再清理素材。

## 构建与验证

构建机需安装 Python 3.10 或更高版本、Windows 自带 .NET Framework 4.x 编译器和 Visual Studio 2022 C++ 构建工具中的 x64 可再发行组件。在仓库根目录执行以下命令。

```powershell
python -B portable\build.py
python -B portable\tests\check.py
```

首次构建从 NuGet、PyPI 和上游代码仓库下载指定版本的组件和许可文本，按 SHA-256 校验后缓存到 `build\portable`。托管库在内存中加载，原生 DLL 使用绝对路径加载。构建若达到 10,000,000 字节会报错。第三方组件版本、上游源码和许可见 [NOTICE.txt](NOTICE.txt) 和应用内 F1。需要替换库时，调整构建脚本中对应的归档路径和摘要，重新运行构建。

测试先将发行 EXE 复制到空目录，只保留 Windows 系统 PATH，检查命令行加载和退出。另编译使用相同源码和嵌入资源的测试程序，验证 44.1 kHz 立体声与 48 kHz 单声道静音样本、八种格式读写、标签开关、二次导出、同名保护、播放时钟、编辑手柄、保存和临时文件清理。界面测试需要可用的 Windows 音频输出设备。测试结果仅代表运行测试的电脑。

拖出测试使用 Windows Shell 的文件夹接收接口进行实际复制，并检查选区时长、重名、取消、关闭后的素材路径及单击跳转。具体 DAW 的导入行为需在对应软件中验证。
