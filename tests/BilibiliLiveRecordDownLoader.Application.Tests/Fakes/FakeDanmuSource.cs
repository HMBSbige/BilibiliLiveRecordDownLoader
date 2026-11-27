using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

internal sealed class FakeDanmuSource(TimeProvider time)
{
	private readonly Channel<FakeDanmuConnection> _connections = Channel.CreateUnbounded<FakeDanmuConnection>();

	public DanmakuReceiveOptions? Options { get; private set; }

	[SuppressMessage("Style", "IDE0060", Justification = "签名要对上 RoomSessionServices.ReceiveDanmu")]
	public async IAsyncEnumerable<DanmakuMessage> ReceiveAsync(long roomId, DanmakuReceiveOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
	{
		Options = options;
		FakeDanmuConnection connection = new(time);
		await _connections.Writer.WriteAsync(connection, cancellationToken);

		await foreach (DanmakuMessage message in connection.ReadAllAsync(cancellationToken))
		{
			yield return message;
		}
	}

	public Task<FakeDanmuConnection> NextConnectionAsync()
	{
		return TestWait.ForAsync(_connections.Reader.ReadAsync, "the room connects to the danmu server", CancellationToken.None);
	}
}

internal sealed class FakeDanmuConnection(TimeProvider time)
{
	private readonly Channel<DanmakuMessage> _messages = Channel.CreateUnbounded<DanmakuMessage>();
	private int _sent;
	private int _handled;

	// 房间处理完这条、来取下一条时才返回
	public async Task SendAsync(DanmakuMessage message)
	{
		int sent = Interlocked.Increment(ref _sent);
		await _messages.Writer.WriteAsync(message with { ReceivedAt = new DanmakuReceiveTime(time.GetTimestamp(), time.GetUtcNow()) });
		await TestWait.UntilAsync(() => Volatile.Read(ref _handled) >= sent, "the room has handled the message", CancellationToken.None);
	}

	public void Close()
	{
		_messages.Writer.TryComplete();
	}

	internal async IAsyncEnumerable<DanmakuMessage> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken)
	{
		while (await _messages.Reader.WaitToReadAsync(cancellationToken))
		{
			while (_messages.Reader.TryRead(out DanmakuMessage? message))
			{
				yield return message;
				Interlocked.Increment(ref _handled);
			}
		}
	}
}
