using BilibiliLiveRecordDownLoader.Infrastructure.Storage;
using OS = TUnit.Core.Enums.OS;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Infrastructure;

public sealed class DiskSpaceProbeTest
{
	[Test]
	public async Task RecordDirectoryThatDoesNotExistYetReportsTheVolumeOfItsParentAsync()
	{
		using TestDirectory directory = new();
		DiskSpaceProbe probe = new();

		DiskSpace existing = await Assert.That(probe.GetDiskSpace(directory.Root)).IsNotNull();
		DiskSpace? missing = probe.GetDiskSpace(directory.Combine(Path.Combine("not", "created", "yet")));

		using (Assert.Multiple())
		{
			await Assert.That(existing.AvailableBytes).IsGreaterThan(0).And.IsLessThanOrEqualTo(existing.TotalBytes);
			await Assert.That(missing?.TotalBytes).IsEqualTo(existing.TotalBytes);
		}
	}

	[Test]
	[ExcludeOn(OS.Windows)]
	public async Task SymlinkedRecordDirectoryReportsTheVolumeItPointsToAsync()
	{
		using TestDirectory directory = new();
		string link = directory.Combine("link");
		Directory.CreateSymbolicLink(link, "/dev");

		DiskSpace? linked = new DiskSpaceProbe().GetDiskSpace(Path.Combine(link, "records"));

		await Assert.That(linked?.TotalBytes).IsEqualTo(new DriveInfo("/dev").TotalSize);
	}
}
