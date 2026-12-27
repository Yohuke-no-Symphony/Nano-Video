# 音频分析与播放

## 工具位置

分析使用 `ffmpeg`，试听使用 `ffplay`。在 Windows 上使用对应的 `.exe`。查找顺序为显式配置的环境变量 `VISUALMUSIC_FFMPEG`、`VISUALMUSIC_FFPLAY`，应用程序同目录，应用旁的 `tools/`，最后是 `PATH`。显式指定的程序不存在时会直接报错。

## 分析

`AudioSource.LoadAsync(path, token)` 选择首条音轨，以 48 kHz 单声道 32 位浮点格式写入临时缓存。声道混合的总增益限制在 1，避免两个相同声道额外放大电平。每分钟缓存约 11.52 MB。调用方应在预览和导出都不再使用该源后调用 `Dispose()`，释放句柄并删除临时缓存。

- `Analyze(seconds, bands)` 以给定位置为中心读取 2048 个样本，约 42.67 ms。时间在素材范围外时返回静音。窗口跨越首尾时以零补齐。不同线程按文件偏移独立读取，可同时跳转预览和逐帧导出。
- `Energy` 为线性 RMS。其余三个数组各有 `bands` 个元素。`Spectrum` 采用 Hann 窗、FFT 和对数频带峰值，`Waveform` 为每段中心的有符号采样，`Envelope` 为每段绝对峰值。
- `GetWaveform(points, token)` 从头扫描缓存，返回整首音频的绝对峰值概览。长文件应在后台生成一次，再由界面复用。

## 播放时钟

`AudioPlayer.Play(path, seconds)` 直接播放原始音轨，保留立体声。启动后依据 ffplay 的 `M-A` 音频时钟更新 `PositionSeconds`，两次报告之间最多插值 50 ms。暂停会保留当前位置并停止子进程，继续或跳转时从目标位置重新启动。跳转精度受输入格式和解码器影响。

`IsPlaying` 表示进程仍在运行，设备错误或进程异常结束后检查 `Error`。调用 `Stop()` 清除当前音轨并归零，关闭工程时释放播放器。只有分析缓存用于取样，播放与导出应引用原始音频。

## 验证

运行 `dotnet test Tests/VisualMusic.Media.Tests -c Release`。测试现场创建双声道 WAV 和 FLAC，检查指定频率、电平、重复跳转、并发读、无效输入、时钟和停止。播放用例使用全零样本，默认使用 SDL 的 `dummy` 驱动。macOS 可设置 `VISUALMUSIC_TEST_AUDIO_DRIVER=coreaudio` 验证本机设备时钟。该项只验证时钟和播放控制，听感与设备延迟需要另行核对。
