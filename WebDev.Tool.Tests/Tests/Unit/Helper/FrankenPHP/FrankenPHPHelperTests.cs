using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper.FrankenPHP;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.FrankenPHP;

[Trait("Category", "Unit")]
public class FrankenPHPHelperTests
{
    [Fact]
    public async Task GetOrDownloadFrankenPHPAsync_Should_Return_Existing_Binary_Path()
    {
        var binDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin");
        var binPath = Path.Combine(binDir, "frankenphp");
        var existedBefore = File.Exists(binPath);

        try
        {
            Directory.CreateDirectory(binDir);
            if (!existedBefore)
            {
                await File.WriteAllTextAsync(binPath, "#!/bin/sh\n");
            }

            var helper = new FrankenPHPHelper(Substitute.For<IDebugOutputHelper>());
            var result = await helper.GetOrDownloadFrankenPHPAsync();

            result.Should().Be(binPath);
        }
        finally
        {
            if (!existedBefore && File.Exists(binPath))
            {
                File.Delete(binPath);
            }
        }
    }

    [Fact]
    public void StopFrankenPHP_Should_Return_False_When_PidFile_Missing()
    {
        using var temp = new TempDirectory();
        var helper = new FrankenPHPHelper(Substitute.For<IDebugOutputHelper>());

        helper.StopFrankenPHP(Path.Combine(temp.Path, ".missing_pid")).Should().BeFalse();
    }
}
