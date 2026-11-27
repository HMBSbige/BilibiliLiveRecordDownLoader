using BilibiliLive.Streams;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;
using BilibiliLiveRecordDownLoader.Infrastructure.Recording;
using System.IO.Pipelines;
using Bili = BilibiliLive.Enums;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RecordingWriteBufferTest
{
	private const int ChunkSize = 64 * 1024;

	private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

	private static readonly TimeSpan ShortDrainTimeout = TimeSpan.FromMilliseconds(100);

	[Test]
	public async Task NetworkKeepsReceivingWhileTheDiskStallsThenEverythingIsWrittenAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(10, false);
		GatedStream output = new();
		Progress progress = new(session.Length);

		Task<StreamEndReason> copy = CopyAsync(session, output, progress, DrainTimeout, TimeProvider.System, cancellationToken);
		await progress.Reached.WaitAsync(TestWait.DefaultTimeout, cancellationToken);
		(int WrittenLength, bool IsFinished) whileStalled = (output.Written.Length, copy.IsCompleted);
		output.Open();
		StreamEndReason reason = await copy;
		byte[] written = output.Written;

		using (Assert.Multiple())
		{
			await Assert.That(whileStalled).IsEqualTo((0, false));
			await Assert.That(reason).IsEqualTo(StreamEndReason.EndOfStream);
			await Assert.That((written.Length, written.AsSpan().CommonPrefixLength(session.Data))).IsEqualTo((session.Data.Length, session.Data.Length));
		}
	}

	[Test]
	public async Task StoppingDrainsWhatWasAlreadyReceivedAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(3, true);
		GatedStream output = new();
		Progress progress = new(session.Length);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

		Task<StreamEndReason> copy = CopyAsync(session, output, progress, DrainTimeout, TimeProvider.System, stop.Token);
		await progress.Reached.WaitAsync(TestWait.DefaultTimeout, cancellationToken);
		await stop.CancelAsync();
		output.Open();

		await Assert.ThrowsAsync<OperationCanceledException>(() => copy);
		byte[] written = output.Written;
		await Assert.That((written.Length, written.AsSpan().CommonPrefixLength(session.Data))).IsEqualTo((session.Data.Length, session.Data.Length));
	}

	[Test]
	public async Task StoppingWhileTheBufferIsFullIsAWriteFailureEvenIfTheDiskRecoversAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(int.MaxValue, false);
		GatedStream output = new();
		using CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

		Task<StreamEndReason> copy = CopyAsync(session, output, new Progress(), DrainTimeout, TimeProvider.System, idle.Token);
		await session.Stalled.WaitAsync(cancellationToken);
		await idle.CancelAsync();
		output.Open();

		await Assert.ThrowsExactlyAsync<RecordingWriteException>(() => copy);
	}

	[Test]
	public async Task WriteFailureStopsReceivingAndSurfacesAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(int.MaxValue, false);
		GatedStream output = new(new IOException("disk full"), new IOException("still full"));
		output.Open();

		await Assert.That(() => CopyAsync(session, output, new Progress(), DrainTimeout, TimeProvider.System, cancellationToken)).Throws<RecordingWriteException>().WithInnerException().WithMessage("disk full");
		await Assert.That(session.WasCancelled).IsTrue();
	}

	[Test]
	public async Task FailureToFlushTheFileOnCloseIsAWriteFailureAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(3, false);
		GatedStream output = new(closeFailure: new IOException("disk full"));
		output.Open();

		await Assert.That(() => CopyAsync(session, output, new Progress(), DrainTimeout, TimeProvider.System, cancellationToken)).Throws<RecordingWriteException>().WithInnerException().WithMessage("disk full");
	}

	[Test]
	public async Task NetworkFailureIsNotReportedAsAWriteFailureAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(3, false, new IOException("connection reset"));
		GatedStream output = new();
		output.Open();

		await Assert.That(() => CopyAsync(session, output, new Progress(), DrainTimeout, TimeProvider.System, cancellationToken)).ThrowsExactly<IOException>().WithMessage("connection reset");
		byte[] written = output.Written;
		await Assert.That((written.Length, written.AsSpan().CommonPrefixLength(session.Data))).IsEqualTo((session.Data.Length, session.Data.Length));
	}

	[Test]
	public async Task DiskThatNeverRecoversCannotHangTheStopAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(1, true);
		GatedStream output = new();
		Progress progress = new(session.Length);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		DelayTrackingTimeProvider time = new();

		Task<StreamEndReason> copy = CopyAsync(session, output, progress, ShortDrainTimeout, time, stop.Token);
		await progress.Reached.WaitAsync(TestWait.DefaultTimeout, cancellationToken);
		await stop.CancelAsync();
		await time.AdvanceThroughAsync(await time.WaitForDelayAsync(ShortDrainTimeout, cancellationToken), cancellationToken);

		await Assert.ThrowsExactlyAsync<RecordingWriteException>(() => copy);
		output.Open();
	}

	[Test]
	public async Task WriteFailingAfterTheDrainTimeoutStillClosesTheFileAsync(CancellationToken cancellationToken)
	{
		ChunkSession session = new(1, true);
		GatedStream output = new(new IOException("the network name is no longer available"));
		Progress progress = new(session.Length);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		DelayTrackingTimeProvider time = new();

		Task<StreamEndReason> copy = CopyAsync(session, output, progress, ShortDrainTimeout, time, stop.Token);
		await progress.Reached.WaitAsync(TestWait.DefaultTimeout, cancellationToken);
		await stop.CancelAsync();
		await time.AdvanceThroughAsync(await time.WaitForDelayAsync(ShortDrainTimeout, cancellationToken), cancellationToken);
		await Assert.ThrowsExactlyAsync<RecordingWriteException>(() => copy);
		output.Open();

		await Assert.That(output.Closed.WaitAsync(TestWait.DefaultTimeout, cancellationToken)).ThrowsNothing();
	}

	private static Task<StreamEndReason> CopyAsync(LiveStreamSession session, Stream file, IProgress<long> progress, TimeSpan drainTimeout, TimeProvider timeProvider, CancellationToken cancellationToken)
	{
		return RecordingWriteBuffer.CopyAsync(session, new SingleFileOutput(file), progress, new Progress(), drainTimeout, timeProvider, cancellationToken);
	}

	private sealed class SingleFileOutput(Stream file) : RecordingOutput
	{
		public override async Task<StreamEndReason> ReceiveAsync(LiveStreamSession session, PipeWriter writer, IProgress<long> progress, CancellationToken cancellationToken)
		{
			return (await session.CopyToAsync(writer.AsStream(), progress, cancellationToken)).ToDomain();
		}

		public override async Task WriteAsync(PipeReader reader, IProgress<long> progress, CancellationToken cancellationToken)
		{
			await reader.CopyToAsync(file, cancellationToken);
			await file.DisposeAsync();
		}

		public override ValueTask AbandonAsync()
		{
			return AbandonAsync(file);
		}
	}

	private sealed class ChunkSession(int chunks, bool waitForCancellation, Exception? failure = null) : LiveStreamSession
	{
		private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public override Uri Source { get; } = new("https://cdn.test/live.flv");

		public Task Stalled => _stalled.Task;

		public byte[] Data { get; } = [.. Enumerable.Range(0, Math.Min(chunks, 16) * ChunkSize).Select(static i => (byte)(i * 31))];

		public long Length => Data.Length;

		public bool WasCancelled { get; private set; }

		public override async Task<Bili.StreamEndReason> CopyToAsync(Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
		{
			try
			{
				for (int chunk = 0; chunk < chunks; ++chunk)
				{
					await Task.Yield();
					cancellationToken.ThrowIfCancellationRequested();

					ValueTask write = destination.WriteAsync(Data.AsMemory(chunk % 16 * ChunkSize, ChunkSize), cancellationToken);

					if (!write.IsCompleted)
					{
						_stalled.TrySetResult();
					}

					await write;
					progress?.Report(ChunkSize);
				}

				if (failure is not null)
				{
					throw failure;
				}

				if (waitForCancellation)
				{
					await Task.Delay(Timeout.Infinite, cancellationToken);
				}

				return Bili.StreamEndReason.EndOfStream;
			}
			catch (OperationCanceledException)
			{
				WasCancelled = true;
				throw;
			}
		}

		public override ValueTask DisposeAsync()
		{
			return ValueTask.CompletedTask;
		}
	}

	private sealed class GatedStream(Exception? failure = null, Exception? closeFailure = null) : Stream
	{
		private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly Lock _lock = new();
		private readonly MemoryStream _written = new();

		public Task Closed => _closed.Task;

		public byte[] Written
		{
			get
			{
				lock (_lock)
				{
					return _written.ToArray();
				}
			}
		}

		public override bool CanRead => false;

		public override bool CanSeek => false;

		public override bool CanWrite => true;

		public override long Length => throw new NotSupportedException();

		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public void Open()
		{
			_gate.TrySetResult();
		}

		public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
		{
			await _gate.Task;

			if (failure is not null)
			{
				throw failure;
			}

			lock (_lock)
			{
				_written.Write(buffer.Span);
			}
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}

		public override void Flush()
		{
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			throw new NotSupportedException();
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			throw new NotSupportedException();
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}

		public override ValueTask DisposeAsync()
		{
			_closed.TrySetResult();
			return closeFailure is null ? base.DisposeAsync() : ValueTask.FromException(closeFailure);
		}
	}

	private sealed class Progress(long expected = long.MaxValue) : IProgress<long>
	{
		private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private long _total;

		public Task Reached => _reached.Task;

		public void Report(long value)
		{
			if (Interlocked.Add(ref _total, value) >= expected)
			{
				_reached.TrySetResult();
			}
		}
	}
}
