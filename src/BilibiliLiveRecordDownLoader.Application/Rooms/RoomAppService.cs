using System.Runtime.CompilerServices;

namespace BilibiliLiveRecordDownLoader.Application.Rooms;

internal sealed class RoomAppService(ILiveRoomApi roomApi, IAppConfigManager configManager, RoomSessionFactory sessionFactory) : IRoomAppService, IRoomDanmakuRegistry
{
	private const int RoomInfoBatchSize = 10;

	private readonly Lock _lock = new();

	// 键都在目录里；启动之后、停止之前目录里的每个房间都有会话
	private readonly Dictionary<long, RoomSession> _sessions = [];

	// 已经移除、还在释放的房间，弹幕写入者可能还要写一会儿；退出时也要等它们，最后一段的后处理才会在退出前登记
	private readonly List<Removal> _closing = [];
	private long _version;

	// 停止之后建的会话没有人再释放，所以不再建会话
	private bool _isStopped;

	// 房间的顺序和设置只记在这里，配置里的房间列表照它整份写回
	private RoomCatalog? _catalog;
	private long _catalogVersion;

	// 只在写配置的回调里读写，配置管理器逐个执行这些回调
	private long _savedVersion;

	public long Version => Interlocked.Read(ref _version);

	// 删除后还在收尾的房间也算，退出前要确认
	public bool IsRecording
	{
		get
		{
			lock (_lock)
			{
				return _closing.Count > 0 || _sessions.Values.Any(static session => session.IsRecording);
			}
		}
	}

	// 第一次用到之前还没按配置建立，这时也还没有会话
	private RoomCatalog Catalog => _catalog ?? RoomCatalog.Empty;

	public IReadOnlyList<RoomSnapshot> GetRooms()
	{
		lock (_lock)
		{
			return [.. OrderedSessions().Select(static session => session.GetSnapshot())];
		}
	}

	public async Task StartAsync(CancellationToken cancellationToken = default)
	{
		await EnsureCatalogAsync(cancellationToken);

		lock (_lock)
		{
			// 启动途中就退出时这里已经停止；不建会话，也不算启动失败
			if (_isStopped)
			{
				return;
			}

			foreach (RoomConfig room in Catalog.Rooms.Where(room => !_sessions.ContainsKey(room.RoomId)))
			{
				RoomSession session = sessionFactory.Create(room, Touch);
				_sessions.Add(room.RoomId, session);
				session.Start();
			}
		}

		Touch();
	}

	public async Task StopAsync()
	{
		RoomSession[] sessions;
		Task[] closing;

		lock (_lock)
		{
			_isStopped = true;
			sessions = [.. OrderedSessions()];
			closing = [.. _closing.Select(static removal => removal.Closed.Task)];
			_sessions.Clear();
		}

		Touch();
		await Task.WhenAll(sessions.Select(static session => session.DisposeAsync().AsTask()).Concat(closing));
	}

	public async Task<RoomSnapshot> AddAsync(RoomSettingsDto settings, CancellationToken cancellationToken = default)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.RoomId);

		// 用户可能输入短号，以接口返回的真实房间号为准
		LiveRoomInfo info;

		try
		{
			info = await roomApi.GetRoomInfoAsync(settings.RoomId, cancellationToken);
		}
		catch (LivePlatformException exception) when (exception.Error is LivePlatformError.RoomNotFound or LivePlatformError.Blocked)
		{
			throw new UserFriendlyException(LivePlatformErrors.ToLookupFailure(exception, settings.RoomId).DisplayText, exception);
		}

		RoomConfig room = (settings with { RoomId = info.RoomId }).ToConfig();
		RoomSession session;
		CatalogChange change;

		await EnsureCatalogAsync(CancellationToken.None);

		lock (_lock)
		{
			ThrowIfStopped();

			if (Catalog.Find(room.RoomId) is not null)
			{
				throw new UserFriendlyException(AppLanguage.Current.RoomAlreadyExists.ToString(room.RoomId.ToString(AppLanguage.FormatCulture)));
			}

			RoomCatalog catalog = Catalog.Add(room);
			session = sessionFactory.Create(room, Touch);
			_sessions.Add(room.RoomId, session);
			change = Commit(catalog);
		}

		session.Apply(info);
		session.Start();
		Touch();

		await SaveAsync(change);

		return session.GetSnapshot();
	}

	public async Task<IReadOnlyList<RoomAddResult>> AddRangeAsync(IReadOnlyList<RoomSettingsDto> settings, CancellationToken cancellationToken = default)
	{
		long[] pending;

		lock (_lock)
		{
			pending = [.. settings.Select(static item => item.RoomId).Where(roomId => roomId > 0 && FindByAnyId(roomId) is null).Distinct()];
		}

		Dictionary<long, RoomLookupFailure> errors = [];
		Dictionary<long, LiveRoomInfo> resolved = await ResolveAsync(pending, errors, cancellationToken);

		RoomAddResult[] results = new RoomAddResult[settings.Count];
		List<(RoomSession Session, LiveRoomInfo Info)> created = [];
		CatalogChange? change = null;

		await EnsureCatalogAsync(CancellationToken.None);

		lock (_lock)
		{
			ThrowIfStopped();

			for (int index = 0; index < settings.Count; ++index)
			{
				results[index] = AddResolved(settings[index], resolved, errors, created);
			}

			if (created.Count > 0)
			{
				change = Commit(Catalog);
			}
		}

		foreach ((RoomSession session, LiveRoomInfo info) in created)
		{
			session.Apply(info);
			session.Start();
		}

		Touch();

		if (change is { } added)
		{
			await SaveAsync(added);
		}

		return results;
	}

	public async IAsyncEnumerable<FollowedRoomDto> GetFollowedRoomsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await using IAsyncEnumerator<FollowedRoom> rooms = roomApi.GetFollowedRoomsAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

		while (await MoveNextFollowedAsync(rooms))
		{
			FollowedRoom room = rooms.Current;
			bool isAdded;

			lock (_lock)
			{
				isAdded = FindByAnyId(room.RoomId) is not null;
			}

			yield return new FollowedRoomDto(room.RoomId, room.UserName, room.Title, room.LiveStatus, isAdded);
		}
	}

	private static async ValueTask<bool> MoveNextFollowedAsync(IAsyncEnumerator<FollowedRoom> rooms)
	{
		try
		{
			return await rooms.MoveNextAsync();
		}
		catch (LivePlatformException exception) when (exception.Error is LivePlatformError.NotLoggedIn)
		{
			throw new LoginRequiredException(exception);
		}
		catch (LivePlatformException exception) when (exception.Error is LivePlatformError.Blocked)
		{
			throw new UserFriendlyException(AppLanguage.Current.RequestRateLimited, exception);
		}
	}

	public async Task UpdateAsync(RoomSettingsDto settings, CancellationToken cancellationToken = default)
	{
		RoomConfig room = settings.ToConfig();
		RoomSession session;
		CatalogChange change;

		// 有会话的房间都在目录里，目录还没建立时也就没有会话
		lock (_lock)
		{
			session = _sessions.GetValueOrDefault(room.RoomId) ?? throw new UserFriendlyException(AppLanguage.Current.InvalidRoomId);
			change = Commit(Catalog.Replace(room));
		}

		session.UpdateSettings(room);

		await SaveAsync(change);
	}

	public async Task MoveAsync(IReadOnlyCollection<long> roomIds, long? before, CancellationToken cancellationToken = default)
	{
		HashSet<long> moving = [.. roomIds];
		CatalogChange change;

		// 目录还没建立时也没有会话，没有可移动的房间
		lock (_lock)
		{
			RoomCatalog catalog = Catalog;
			RoomCatalog moved = catalog.Move(moving, before);

			if (ReferenceEquals(moved, catalog))
			{
				return;
			}

			change = Commit(moved);
		}

		Touch();

		await SaveAsync(change);
	}

	public async Task RemoveAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken = default)
	{
		HashSet<long> removing = [.. roomIds];
		Removal removal;
		CatalogChange change;

		await EnsureCatalogAsync(CancellationToken.None);

		lock (_lock)
		{
			removal = new Removal([.. OrderedSessions().Where(session => removing.Contains(session.RoomId))]);

			foreach (RoomSession session in removal.Sessions)
			{
				_sessions.Remove(session.RoomId);
			}

			change = Commit(Catalog.Remove(removing));
			_closing.Add(removal);
		}

		Touch();

		try
		{
			await SaveAsync(change);
		}
		finally
		{
			try
			{
				await Task.WhenAll(removal.Sessions.Select(static session => session.DisposeAsync().AsTask()));
			}
			finally
			{
				lock (_lock)
				{
					_closing.Remove(removal);
				}

				removal.Closed.SetResult();
			}
		}
	}

	// 分批查询：逐个并发请求更容易被风控拦截，之后录制也拿不到候选流
	public async Task RefreshAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken = default)
	{
		(RoomSession Session, long DanmuVersion)[] targets;

		lock (_lock)
		{
			targets = [.. OrderedSessions().Where(session => roomIds.Contains(session.RoomId)).Select(static session => (session, session.DanmuVersion))];
		}

		Dictionary<long, RoomLookupFailure> errors = [];
		Dictionary<long, LiveRoomInfo> infos = await ResolveAsync([.. targets.Select(static target => target.Session.RoomId)], errors, cancellationToken);

		foreach ((RoomSession session, long danmuVersion) in targets)
		{
			if (infos.GetValueOrDefault(session.RoomId) is { } info)
			{
				session.Apply(info, danmuVersion);
			}
		}

		if (errors.Count > 0)
		{
			throw new UserFriendlyException(string.Join(Environment.NewLine, errors.Values.Select(static failure => failure.DisplayText).Distinct(StringComparer.Ordinal)));
		}
	}

	public async Task<string> GetDirectoryAsync(long roomId, CancellationToken cancellationToken = default)
	{
		AppConfig config = await configManager.GetAsync(cancellationToken);
		return RecordingFileLayout.GetRoomDirectory(config.RecordDirectory, roomId);
	}

	public IDanmakuFeed? TrySubscribe(long roomId)
	{
		RoomSession? session;

		lock (_lock)
		{
			session = _sessions.GetValueOrDefault(roomId);
		}

		return session is null ? null : new Feed(roomId, session.Danmaku.Feed, session.Danmaku.Subscribe());
	}

	public bool IsWritingDanmakuFile(string path)
	{
		lock (_lock)
		{
			return _sessions.Values.Concat(_closing.SelectMany(static removal => removal.Sessions)).Any(session => session.Danmaku.IsWriting(path));
		}
	}

	// 在锁内调用
	private IEnumerable<RoomSession> OrderedSessions()
	{
		foreach (RoomConfig room in Catalog.Rooms)
		{
			if (_sessions.TryGetValue(room.RoomId, out RoomSession? session))
			{
				yield return session;
			}
		}
	}

	// 在锁内调用；查询房间信息时停止的话，添加也在这里失败
	private void ThrowIfStopped()
	{
		if (_isStopped)
		{
			throw new OperationCanceledException();
		}
	}

	// 在锁内调用
	private RoomSession? FindByAnyId(long roomId)
	{
		return roomId > 0 ? OrderedSessions().FirstOrDefault(session => session.RoomId == roomId || session.ShortId == roomId) : null;
	}

	// 在锁内调用；新房间先加进目录和会话，由调用方提交目录，再到锁外应用房间信息并启动
	private RoomAddResult AddResolved(RoomSettingsDto settings, Dictionary<long, LiveRoomInfo> resolved, Dictionary<long, RoomLookupFailure> errors, List<(RoomSession Session, LiveRoomInfo Info)> created)
	{
		long requested = settings.RoomId;

		if (requested <= 0)
		{
			return new RoomAddResult.Failed(requested, new RoomLookupFailure.InvalidRoomId());
		}

		if (!resolved.TryGetValue(requested, out LiveRoomInfo? info))
		{
			return FindByAnyId(requested) is not null ? new RoomAddResult.Skipped(requested) : new RoomAddResult.Failed(requested, errors.GetValueOrDefault(requested) ?? new RoomLookupFailure.InvalidRoomId());
		}

		// 同一批里的短号和长号可能指向同一个房间
		if (Catalog.Find(info.RoomId) is not null)
		{
			return new RoomAddResult.Skipped(requested);
		}

		RoomConfig room = (settings with { RoomId = info.RoomId }).ToConfig();
		RoomCatalog catalog = Catalog.Add(room);
		RoomSession session = sessionFactory.Create(room, Touch);
		_catalog = catalog;
		_sessions.Add(room.RoomId, session);
		created.Add((session, info));
		return new RoomAddResult.Added(requested);
	}

	private async Task<Dictionary<long, LiveRoomInfo>> ResolveAsync(IReadOnlyList<long> roomIds, Dictionary<long, RoomLookupFailure> errors, CancellationToken cancellationToken)
	{
		Dictionary<long, LiveRoomInfo> resolved = [];
		List<long> missing = [];

		try
		{
			foreach (long[] chunk in roomIds.Chunk(RoomInfoBatchSize))
			{
				IReadOnlyList<LiveRoomInfo> infos;

				try
				{
					infos = await roomApi.GetRoomInfosAsync(chunk, cancellationToken);
				}
				catch (LivePlatformException exception) when (exception.Error is not LivePlatformError.Blocked)
				{
					missing.AddRange(chunk);
					continue;
				}

				foreach (long roomId in chunk)
				{
					if (infos.FirstOrDefault(candidate => candidate.RoomId == roomId || candidate.ShortId == roomId) is { } info)
					{
						resolved[roomId] = info;
					}
					else
					{
						missing.Add(roomId);
					}
				}
			}

			foreach (long roomId in missing)
			{
				try
				{
					resolved[roomId] = await roomApi.GetRoomInfoAsync(roomId, cancellationToken);
				}
				catch (LivePlatformException exception) when (exception.Error is not LivePlatformError.Blocked)
				{
					errors[roomId] = LivePlatformErrors.ToLookupFailure(exception, roomId);
				}
			}
		}
		// 网络错误或被风控拦截时后面的请求也会失败，继续请求只会更容易被拦截
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			RoomLookupFailure error = LivePlatformErrors.ToLookupFailure(exception);

			foreach (long roomId in roomIds.Where(roomId => !resolved.ContainsKey(roomId)))
			{
				errors.TryAdd(roomId, error);
			}
		}

		return resolved;
	}

	// 目录在第一次用到时按配置建立；启动之前就能增删房间，这时也要先建好，整份写回配置时才不会丢掉还没启动的房间
	private async ValueTask EnsureCatalogAsync(CancellationToken cancellationToken)
	{
		if (Volatile.Read(ref _catalog) is not null)
		{
			return;
		}

		AppConfig config = await configManager.GetAsync(cancellationToken);

		lock (_lock)
		{
			_catalog ??= RoomCatalog.Create(config.Rooms);
		}
	}

	// 在锁内调用
	private CatalogChange Commit(RoomCatalog catalog)
	{
		_catalog = catalog;
		return new CatalogChange(++_catalogVersion, catalog.Rooms);
	}

	// 会话已经改好了，配置不能因为调用方取消而跟它对不上
	// 并发修改时各自写配置的先后可能和改目录的先后不同：整份写回目录，并且不用旧的目录覆盖新的，配置的顺序才跟会话一致
	private ValueTask SaveAsync(CatalogChange change)
	{
		return configManager.UpdateAsync(config =>
		{
			if (change.Version <= _savedVersion)
			{
				return config;
			}

			_savedVersion = change.Version;
			return config with { Rooms = change.Rooms };
		}, CancellationToken.None);
	}

	private void Touch()
	{
		Interlocked.Increment(ref _version);
	}

	private readonly record struct CatalogChange(long Version, IReadOnlyList<RoomConfig> Rooms);

	// 释放失败由 RemoveAsync 报告，Closed 只表示收尾结束
	private sealed class Removal(RoomSession[] sessions)
	{
		public RoomSession[] Sessions { get; } = sessions;

		public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	private sealed class Feed(long roomId, DanmakuLiveFeed feed, IDisposable subscription) : IDanmakuFeed
	{
		public long RoomId { get; } = roomId;

		public long Version => feed.Version;

		public DanmakuFeedStatus Status => feed.Status;

		public IReadOnlyList<LiveDanmakuEntryDto> GetEntries(long afterSequence)
		{
			return feed.GetEntries(afterSequence);
		}

		public void Dispose()
		{
			subscription.Dispose();
		}
	}
}
