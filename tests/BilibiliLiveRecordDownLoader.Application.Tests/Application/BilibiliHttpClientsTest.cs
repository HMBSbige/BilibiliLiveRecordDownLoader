using BilibiliLive.Http;
using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Infrastructure.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class BilibiliHttpClientsTest
{
	private const string LoginCookie = "SESSDATA=secret";
	private const string RedirectTarget = "http://cdn.test/live.flv";

	private static ServiceProvider CreateServices(LoopbackServer server, string clientName)
	{
		AppConfig config = AppConfig.CreateDefault() with { Cookie = LoginCookie };

		ServiceCollection services = new();
		services.AddSingleton<IAppConfigManager>(new FakeConfigManager(config));
		services.AddBilibiliHttpClients();
		services.AddHttpClient(clientName).ConfigurePrimaryHttpMessageHandler((handler, _) => ((SocketsHttpHandler)handler).ConnectCallback = server.ConnectAsync);
		return services.BuildServiceProvider();
	}

	[Test]
	public async Task ApiClientDoesNotFollowRedirectsAsync(CancellationToken cancellationToken)
	{
		await using LoopbackServer server = new();
		await using ServiceProvider services = CreateServices(server, HttpClientNames.BilibiliApi);
		HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientNames.BilibiliApi);

		using HttpResponseMessage response = await client.GetAsync("http://api.live.bilibili.com/redirect", cancellationToken);
		ReceivedRequest request = await Assert.That(server.Requests).HasSingleItem();

		using (Assert.Multiple())
		{
			await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Found);
			await Assert.That(request.Host).IsEqualTo("api.live.bilibili.com");
			await Assert.That(request.Cookie).Contains(LoginCookie);
		}
	}

	[Test]
	public async Task StreamClientFollowsRedirectsWithoutTheLoginCookieAsync(CancellationToken cancellationToken)
	{
		await using LoopbackServer server = new();
		await using ServiceProvider services = CreateServices(server, HttpClientNames.BilibiliStream);
		HttpClient client = services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientNames.BilibiliStream);

		using HttpResponseMessage response = await client.GetAsync("http://live.bilibili.com/redirect", cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
			await Assert.That(server.Requests).IsEquivalentTo([new ReceivedRequest("live.bilibili.com", null), new ReceivedRequest("cdn.test", null)], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task RequestsUseTheLoadedConfigWithoutWaitingForTheConfigLockAsync(CancellationToken cancellationToken)
	{
		AppConfig loaded = AppConfig.CreateDefault() with
		{
			UserAgent = "loaded-agent",
			Cookie = LoginCookie
		};
		TaskCompletionSource<AppConfig> locked = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CapturingHandler inner = new();
		using HttpMessageInvoker invoker = CreateInvoker(new PendingConfigManager(loaded, locked.Task), inner);

		Task<HttpResponseMessage> sending = invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://api.live.bilibili.com/"), cancellationToken);
		await TestWait.ForAsync(sending, "the request is sent while the config lock is held", cancellationToken);
		using HttpResponseMessage response = await sending;

		using (Assert.Multiple())
		{
			await Assert.That(inner.UserAgent).IsEqualTo("loaded-agent");
			await Assert.That(inner.Cookie).Contains(LoginCookie);
		}
	}

	[Test]
	public async Task RequestsWaitForTheConfigBeforeItIsLoadedAsync(CancellationToken cancellationToken)
	{
		AppConfig config = AppConfig.CreateDefault() with { Cookie = LoginCookie };
		TaskCompletionSource<AppConfig> loading = new(TaskCreationOptions.RunContinuationsAsynchronously);
		CapturingHandler inner = new();
		using HttpMessageInvoker invoker = CreateInvoker(new PendingConfigManager(null, loading.Task), inner);

		Task<HttpResponseMessage> sending = invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://api.live.bilibili.com/"), cancellationToken);
		await Assert.That(sending.IsCompleted).IsFalse();

		loading.SetResult(config);
		await TestWait.ForAsync(sending, "the request is sent once the config is loaded", cancellationToken);
		using HttpResponseMessage response = await sending;
		await Assert.That(inner.Cookie).Contains(LoginCookie);
	}

	private static HttpMessageInvoker CreateInvoker(IAppConfigManager configManager, HttpMessageHandler inner)
	{
		ServiceCollection services = new();
		services.AddSingleton(configManager);
		services.AddBilibiliHttpClients();
		using ServiceProvider provider = services.BuildServiceProvider();
		return new HttpMessageInvoker(new BilibiliRequestHandler(provider.GetRequiredService<BilibiliIdentity>()) { InnerHandler = inner });
	}

	private sealed record ReceivedRequest(string Host, string? Cookie);

	// GetAsync 一直等到 config 完成，模拟配置锁被保存占着或配置还在加载
	private sealed class PendingConfigManager(AppConfig? loadedConfig, Task<AppConfig> config) : IAppConfigManager
	{
		public bool IsLegacyConfigImported => false;

		public AppConfig? LoadedConfig => loadedConfig;

		public ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default)
		{
			return new ValueTask<AppConfig>(config.WaitAsync(cancellationToken));
		}

		public ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}

		public ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
		{
			throw new NotSupportedException();
		}
	}

	private sealed class CapturingHandler : HttpMessageHandler
	{
		public string? UserAgent { get; private set; }

		public string? Cookie { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			UserAgent = request.Headers.UserAgent.ToString();
			Cookie = request.Headers.TryGetValues("Cookie", out IEnumerable<string>? values) ? string.Join("; ", values) : null;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}
	}

	private sealed class LoopbackServer : IAsyncDisposable
	{
		private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
		private readonly CancellationTokenSource _stop = new();
		private readonly Task _serving;

		public LoopbackServer()
		{
			_listener.Start();
			_serving = ServeAsync(_stop.Token);
		}

		public ConcurrentQueue<ReceivedRequest> Requests { get; } = new();

		[SuppressMessage("Style", "IDE0060", Justification = "签名要对上 SocketsHttpHandler.ConnectCallback")]
		public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
		{
			Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

			try
			{
				await socket.ConnectAsync(_listener.LocalEndpoint, cancellationToken);
				return new NetworkStream(socket, true);
			}
			catch
			{
				socket.Dispose();
				throw;
			}
		}

		public async ValueTask DisposeAsync()
		{
			await _stop.CancelAsync();
			_listener.Dispose();
			await _serving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
			_stop.Dispose();
		}

		private async Task ServeAsync(CancellationToken cancellationToken)
		{
			while (!cancellationToken.IsCancellationRequested)
			{
				using TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken);
				await using NetworkStream stream = client.GetStream();
				using StreamReader reader = new(stream, Encoding.ASCII, false, 1024, true);

				string path = (await reader.ReadLineAsync(cancellationToken))?.Split(' ')[1] ?? string.Empty;
				Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

				while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
				{
					string[] header = line.Split(':', 2, StringSplitOptions.TrimEntries);
					headers[header[0]] = header[1];
				}

				Requests.Enqueue(new ReceivedRequest(headers["Host"], headers.GetValueOrDefault("Cookie")));

				string status = path is "/redirect" ? $"302 Found\r\nLocation: {RedirectTarget}" : "200 OK";
				await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), cancellationToken);
			}
		}
	}
}
