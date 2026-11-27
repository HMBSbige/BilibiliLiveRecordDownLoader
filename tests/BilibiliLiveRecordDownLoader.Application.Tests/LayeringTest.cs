using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.ViewModels;

namespace BilibiliLiveRecordDownLoader.Application.Tests;

// 只看得到实际用到的程序集，项目引用了但没有用到的库不算
public sealed class LayeringTest
{
	// 哔哩哔哩接口和媒体处理的库只由基础设施层使用，换掉时内层不受影响
	[Test]
	[Arguments(typeof(StreamQuality), DisplayName = "Domain.Shared")]
	[Arguments(typeof(AppConfig), DisplayName = "Domain")]
	[Arguments(typeof(IAccountAppService), DisplayName = "Application.Contracts")]
	[Arguments(typeof(ApplicationServiceCollectionExtensions), DisplayName = "Application")]
	[Arguments(typeof(ViewModelBase), DisplayName = "ViewModels")]
	public async Task InnerLayersDoNotReferenceTheLibrariesAsync(Type type)
	{
		await Assert.That(References(type)).DoesNotContain("BilibiliLive").And.DoesNotContain("MediaToolkit");
	}

	// 基础设施层只实现领域层的端口，不依赖用例和契约
	[Test]
	public async Task InfrastructureDoesNotReferenceTheApplicationAsync()
	{
		await Assert.That(References(typeof(InfrastructureServiceCollectionExtensions))).DoesNotContain(typeof(ApplicationServiceCollectionExtensions).Assembly.GetName().Name).And.DoesNotContain(typeof(IAccountAppService).Assembly.GetName().Name);
	}

	private static string?[] References(Type type)
	{
		return [.. type.Assembly.GetReferencedAssemblies().Select(static name => name.Name)];
	}
}
