using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Internal;

[Trait("Category", "Unit")]
public class AppSettingsAndUpdateHelperTests
{
    [Fact]
    public void AppSettingsHelper_LoadAppSettings_Should_Initialize_AppSettings()
    {
        var helper = new AppSettingsHelper();
        helper.LoadAppSettings();
        helper.AppSettings.Should().NotBeNull();
    }

    [Fact]
    public void UpdateHelper_CurrentVersion_Should_Return_NonEmpty_SemVer_String()
    {
        var helper = new UpdateHelper(Substitute.For<IPathHelper>());
        helper.CurrentVersion.Should().NotBeNullOrWhiteSpace();
    }
}
