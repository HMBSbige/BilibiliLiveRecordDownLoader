using BilibiliLiveRecordDownLoader.Application.Danmaku;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Danmaku;

public sealed class RawDanmakuArchiveTest
{
	private static readonly DateTimeOffset Start = new(2024, 5, 6, 12, 0, 0, TimeSpan.Zero);

	private readonly FakeTimeProvider _time = new(Start);
	private readonly DanmakuReceiveOptions _options = new();
	private readonly RawStore _store = new();
	private readonly ListLogger _logger = new();
	private readonly DanmakuFileConnection _connection;
	private readonly RawDanmakuArchive _archive;

	public RawDanmakuArchiveTest()
	{
		_connection = new DanmakuFileConnection(_time);
		_archive = new RawDanmakuArchive(_store, _options, _logger);
	}

	[Test]
	public async Task RawMessagesAreParsedOnlyWhileTheFileIsOpenAsync()
	{
		await _archive.OpenAsync("a", false, _connection);
		(bool IsOpen, bool IncludeRaw) notSaved = (_archive.IsOpen, _options.IncludeRaw);
		await _archive.OpenAsync("a", true, _connection);
		(bool IsOpen, bool IncludeRaw) saved = (_archive.IsOpen, _options.IncludeRaw);
		await _archive.OpenAsync("b", false, _connection);
		(bool IsOpen, bool IncludeRaw) turnedOff = (_archive.IsOpen, _options.IncludeRaw);

		using (Assert.Multiple())
		{
			await Assert.That((notSaved, saved, turnedOff)).IsEqualTo(((false, false), (true, true), (false, false)));
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a close"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task TheFileKeepsTheFirstStemOfTheSessionAsync()
	{
		await _archive.OpenAsync("a", true, _connection);
		await _archive.OpenAsync("b", true, _connection);
		await _archive.CloseAsync();
		await _archive.OpenAsync("c", true, _connection);
		await _archive.EndSessionAsync();
		await _archive.OpenAsync("d", true, _connection);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a close", "a open", "a close", "d open"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task ReopeningOpensOnlyAFileAlreadyOpenedInTheSessionAsync()
	{
		await _archive.ReopenAsync(true, _connection);
		await _archive.OpenAsync("a", true, _connection);
		await _archive.CloseAsync();
		await _archive.ReopenAsync(false, _connection);
		bool isOpenWhenNotSaved = _archive.IsOpen;
		await _archive.ReopenAsync(true, _connection);
		await _archive.EndSessionAsync();
		await _archive.ReopenAsync(true, _connection);

		using (Assert.Multiple())
		{
			await Assert.That(isOpenWhenNotSaved).IsFalse();
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a close", "a open", "a close"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task WritesReachOnlyAnOpenFileAsync(CancellationToken cancellationToken)
	{
		await WriteEachKindAsync(cancellationToken);
		TimeSpan? dueWhileClosed = _archive.FlushDueIn;
		await _archive.OpenAsync("a", true, _connection);
		_store.Writers[^1].FlushDueIn = TimeSpan.FromSeconds(3);
		await WriteEachKindAsync(cancellationToken);
		TimeSpan? dueWhileOpen = _archive.FlushDueIn;

		using (Assert.Multiple())
		{
			await Assert.That((dueWhileClosed, dueWhileOpen)).IsEqualTo((null, TimeSpan.FromSeconds(3)));
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a DANMU_MSG t=0 {}", "a connected t=0 anonymous=True masked=?", "a disconnected t=1", "a flush"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task AFileOpenedWhileConnectedRecordsTheConnectionOnceAsync(CancellationToken cancellationToken)
	{
		DanmakuMessage.Connected connected = Connected(0);
		_connection.OnConnected(connected);
		_ = _connection.TakePendingConnection();
		_connection.Confirm(connected, true);
		_time.Advance(TimeSpan.FromSeconds(5));
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=0 anonymous=True masked=True"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFileOpenedWhileTheConnectionIsPendingRecordsItOnceSettledAsync(CancellationToken cancellationToken)
	{
		DanmakuMessage.Connected connected = Connected(42);
		_connection.OnConnected(connected);
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);
		string[] whilePending = [.. _store.Events];
		_ = _connection.TakePendingConnection();
		_connection.Confirm(connected, false);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(whilePending).IsEquivalentTo(["a open"], CollectionOrdering.Matching);
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=0 anonymous=False masked=False"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task AFileOpenedWhileAReconnectionIsPendingRecordsTheNewConnectionAsync(CancellationToken cancellationToken)
	{
		DanmakuMessage.Connected previous = Connected(0);
		_connection.OnConnected(previous);
		_ = _connection.TakePendingConnection();
		_connection.Confirm(previous, true);
		_time.Advance(TimeSpan.FromSeconds(1));
		DanmakuMessage.Connected reconnected = Connected(42);
		_connection.OnConnected(reconnected);
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);
		_ = _connection.TakePendingConnection();
		_connection.Confirm(reconnected, false);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=1 anonymous=False masked=False"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFileOpenedWhileDisconnectedRecordsTheConnectionOnlyFromItsAuthenticationAsync(CancellationToken cancellationToken)
	{
		await _archive.OpenAsync("a", true, _connection);
		DanmakuMessage.Connected connected = Connected(0);
		_connection.OnConnected(connected);
		await _archive.WriteConnectedAsync(connected, cancellationToken);
		bool isOpen = _archive.IsOpen;
		_ = _connection.TakePendingConnection();
		_connection.Confirm(connected, true);
		await _archive.OnConnectionConfirmedAsync(isOpen, _connection, cancellationToken);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=0 anonymous=True masked=?"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AnAuthenticationWrittenToAWaitingFileIsNotRecordedAgainOnceSettledAsync(CancellationToken cancellationToken)
	{
		_connection.OnConnected(Connected(0));
		await _archive.OpenAsync("a", true, _connection);
		_time.Advance(TimeSpan.FromSeconds(1));
		DanmakuMessage.Connected again = Connected(0);
		_connection.OnConnected(again);
		await _archive.WriteConnectedAsync(again, cancellationToken);
		_ = _connection.TakePendingConnection();
		_connection.Confirm(again, true);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=1 anonymous=True masked=?"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFileOpenedWhilePlacingTheConnectionRecordsItOnceConfirmedAsync(CancellationToken cancellationToken)
	{
		DanmakuMessage.Connected connected = Connected(0);
		_connection.OnConnected(connected);
		_ = _connection.TakePendingConnection();
		bool wasOpen = _archive.IsOpen;
		await _archive.OpenAsync("a", true, _connection);
		_connection.Confirm(connected, true);
		await _archive.OnConnectionConfirmedAsync(wasOpen, _connection, cancellationToken);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=0 anonymous=True masked=True"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AConnectionStillAwaitedWhenRecordingEndsIsRecordedUnmaskedAsync()
	{
		DanmakuMessage.Connected connected = Connected(0);
		_connection.OnConnected(connected);
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteAwaitedConnectionAsync(connected);
		await _archive.WriteAwaitedConnectionAsync(connected);

		await Assert.That(_store.Events).IsEquivalentTo(["a open", "a connected t=0 anonymous=True masked=False"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task NoConnectionIsAwaitedByAFileOpenedWhileDisconnectedAsync()
	{
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteAwaitedConnectionAsync(Connected(0));

		await Assert.That(_store.Events).IsEquivalentTo(["a open"], CollectionOrdering.Matching);
	}

	[Test]
	public async Task AFailedWriteClosesTheFileUntilTheNextOpenAsync(CancellationToken cancellationToken)
	{
		_store.Fails = static step => step is "a FAILED t=0 {}";
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteAsync(Raw("FAILED"), cancellationToken);
		(bool IsOpen, bool IncludeRaw) afterFailure = (_archive.IsOpen, _options.IncludeRaw);
		await _archive.WriteAsync(Raw("DROPPED"), cancellationToken);
		await _archive.OpenAsync("b", true, _connection);
		await _archive.WriteAsync(Raw("WRITTEN"), cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(afterFailure).IsEqualTo((false, false));
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a FAILED t=0 {}", "a close", "a open", "a WRITTEN t=0 {}"], CollectionOrdering.Matching);
			await Assert.That(_logger.Entries).IsEquivalentTo([(LogLevel.Warning, "Failed to write raw danmaku, they are no longer saved until the next file")], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task AFileThatFailsToCloseIsLoggedOnceAsync(CancellationToken cancellationToken)
	{
		_store.Fails = static step => step is "a FAILED t=0 {}" or "a close";
		await _archive.OpenAsync("a", true, _connection);
		await _archive.WriteAsync(Raw("FAILED"), cancellationToken);
		int afterFailedWrite = _logger.Entries.Count;
		await _archive.OpenAsync("a", true, _connection);
		await _archive.CloseAsync();

		using (Assert.Multiple())
		{
			await Assert.That(afterFailedWrite).IsEqualTo(1);
			await Assert.That(_logger.Entries).IsEquivalentTo([(LogLevel.Warning, "Failed to write raw danmaku, they are no longer saved until the next file"), (LogLevel.Warning, "Failed to write raw danmaku, they are no longer saved until the next file")], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task AFileThatCannotBeCreatedIsTriedAgainAtTheNextOpenAsync(CancellationToken cancellationToken)
	{
		_store.Fails = static step => step is "a open";
		DanmakuMessage.Connected connected = Connected(0);
		_connection.OnConnected(connected);
		await _archive.OpenAsync("a", true, _connection);
		(bool IsOpen, bool IncludeRaw) afterFailure = (_archive.IsOpen, _options.IncludeRaw);
		_store.Fails = static _ => false;
		await _archive.OpenAsync("b", true, _connection);
		_ = _connection.TakePendingConnection();
		_connection.Confirm(connected, true);
		await _archive.WriteConnectionAsync(_connection, cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(afterFailure).IsEqualTo((false, false));
			await Assert.That(_store.Events).IsEquivalentTo(["a open", "a open", "a connected t=0 anonymous=True masked=True"], CollectionOrdering.Matching);
			await Assert.That(_logger.Entries).IsEquivalentTo([(LogLevel.Warning, "Failed to create a" + RecordingFileLayout.RawDanmakuExtension)], CollectionOrdering.Matching);
		}
	}

	private async Task WriteEachKindAsync(CancellationToken cancellationToken)
	{
		await _archive.WriteAsync(Raw("DANMU_MSG"), cancellationToken);
		await _archive.WriteConnectedAsync(Connected(0), cancellationToken);
		await _archive.WriteDisconnectedAsync(Start.AddSeconds(1), cancellationToken);
		await _archive.FlushIfDueAsync(cancellationToken);
	}

	private DanmakuReceiveTime ReceivedNow()
	{
		return new DanmakuReceiveTime(_time.GetTimestamp(), _time.GetUtcNow());
	}

	private DanmakuMessage.Connected Connected(long userId)
	{
		return new DanmakuMessage.Connected(userId) { ReceivedAt = ReceivedNow() };
	}

	private DanmakuMessage.Raw Raw(string command)
	{
		return new DanmakuMessage.Raw(command, "{}"u8.ToArray()) { ReceivedAt = ReceivedNow() };
	}

	// 按调用的先后记下每个原始消息文件的打开、写入和关闭，主干后面不带扩展名；时间是距 Start 的秒数
	private sealed class RawStore : IDanmakuFileStore
	{
		public List<string> Events { get; } = [];

		public List<RawWriter> Writers { get; } = [];

		// 参数是记下的那一步，返回 true 时这一步抛出 IOException
		public Func<string, bool> Fails { get; set; } = static _ => false;

		public IRawDanmakuWriter OpenRaw(string path)
		{
			string stem = path.EndsWith(RecordingFileLayout.RawDanmakuExtension, StringComparison.Ordinal) ? path[..^RecordingFileLayout.RawDanmakuExtension.Length] : path;
			string step = $"{stem} open";
			Events.Add(step);

			if (Fails(step))
			{
				throw new IOException("拒绝访问");
			}

			RawWriter writer = new(this, stem);
			Writers.Add(writer);
			return writer;
		}

		// 和真实的写入器一样，失败放在返回的任务里
		public ValueTask Record(string step)
		{
			Events.Add(step);
			return Fails(step) ? ValueTask.FromException(new IOException("磁盘已满")) : ValueTask.CompletedTask;
		}

		public Task<IDanmakuWriter> CreateAsync(string path, DanmakuFileHeader header, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task<DanmakuFile> ReadAsync(string path, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}

		public Task<IReadOnlyList<DanmakuRecord>> RewriteOffsetAsync(string path, TimeSpan offset, CancellationToken cancellationToken)
		{
			throw new NotSupportedException();
		}
	}

	private sealed class RawWriter(RawStore store, string stem) : IRawDanmakuWriter
	{
		public TimeSpan? FlushDueIn { get; set; }

		public ValueTask WriteAsync(DateTimeOffset time, string command, ReadOnlySpan<byte> json, CancellationToken cancellationToken)
		{
			return store.Record($"{stem} {command} t={Seconds(time)} {Encoding.UTF8.GetString(json)}");
		}

		public ValueTask WriteConnectedAsync(DateTimeOffset time, bool anonymous, bool? masked, CancellationToken cancellationToken)
		{
			return store.Record($"{stem} connected t={Seconds(time)} anonymous={anonymous} masked={masked?.ToString() ?? "?"}");
		}

		public ValueTask WriteDisconnectedAsync(DateTimeOffset time, CancellationToken cancellationToken)
		{
			return store.Record($"{stem} disconnected t={Seconds(time)}");
		}

		public ValueTask FlushIfDueAsync(CancellationToken cancellationToken)
		{
			return store.Record($"{stem} flush");
		}

		public ValueTask DisposeAsync()
		{
			return store.Record($"{stem} close");
		}

		private static string Seconds(DateTimeOffset time)
		{
			return ((long)(time - Start).TotalSeconds).ToString(CultureInfo.InvariantCulture);
		}
	}

	private sealed class ListLogger : ILogger
	{
		public List<(LogLevel Level, string Message)> Entries { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return true;
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			Entries.Add((logLevel, formatter(state, exception)));
		}
	}
}
