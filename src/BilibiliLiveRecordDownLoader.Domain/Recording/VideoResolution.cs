namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// 显示尺寸，已去掉编码时补齐的裁剪区域
public readonly record struct VideoResolution(int Width, int Height);
