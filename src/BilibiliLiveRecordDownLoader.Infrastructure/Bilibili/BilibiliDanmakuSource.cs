using BilibiliLive.Danmu;
using System.Runtime.CompilerServices;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;

internal sealed class BilibiliDanmakuSource(DanmuClient danmuClient) : IDanmakuSource
{
	public async IAsyncEnumerable<DanmakuMessage> ReceiveAsync(long roomId, DanmakuReceiveOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
	{
		// 客户端每个 WebSocket 帧都重新读开关，房间关掉解析时要立即生效，所以随 Changed 同步写过去
		DanmuReceiveOptions clientOptions = new();
		Lock copyLock = new();
		options.Changed += Copy;

		try
		{
			// 先订阅再拷贝：订阅前的修改由这次拷贝带上，之后的修改由 Changed 带上
			Copy();

			await foreach (DanmuMessage message in danmuClient.ReceiveAsync(roomId, clientOptions, cancellationToken))
			{
				yield return message.ToDomain();
			}
		}
		finally
		{
			options.Changed -= Copy;
		}

		// 加锁才不会让较早读到的旧值覆盖 Changed 刚写过去的新值
		void Copy()
		{
			lock (copyLock)
			{
				clientOptions.IncludeChat = options.IncludeChat;
				clientOptions.IncludeRaw = options.IncludeRaw;
			}
		}
	}
}
