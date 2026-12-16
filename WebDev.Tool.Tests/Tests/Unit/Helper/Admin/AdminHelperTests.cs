using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Helper.Admin;
using WebDev.Tool.Helper.FrankenPHP;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Admin;

[Trait("Category", "Unit")]
public class AdminHelperTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void StartAdmin_Should_Return_False_For_Invalid_Port(int port)
    {
        var franken = Substitute.For<IFrankenPHPHelper>();
        var updater = Substitute.For<IAdminUpdateHelper>();
        var helper = new AdminHelper(franken, updater);

        helper.StartAdmin(port).Should().BeFalse();
        franken.DidNotReceive().GetOrDownloadFrankenPHPAsync();
    }

    [Fact]
    public void StartAdmin_Should_Return_False_When_FrankenPHP_Download_Fails()
    {
        var franken = Substitute.For<IFrankenPHPHelper>();
        var updater = Substitute.For<IAdminUpdateHelper>();
        franken.GetOrDownloadFrankenPHPAsync().Returns(Task.FromResult<string>(null!));

        var helper = new AdminHelper(franken, updater);
        helper.StartAdmin(8000).Should().BeFalse();
        updater.DidNotReceive().InstallOrUpdateIfNeededAsync();
    }

    [Fact]
    public void StartAdmin_Should_Return_False_When_Admin_Update_Fails()
    {
        var franken = Substitute.For<IFrankenPHPHelper>();
        var updater = Substitute.For<IAdminUpdateHelper>();
        franken.GetOrDownloadFrankenPHPAsync().Returns(Task.FromResult("/usr/local/bin/frankenphp"));
        updater.InstallOrUpdateIfNeededAsync().Returns(Task.FromResult(false));

        var helper = new AdminHelper(franken, updater);
        helper.StartAdmin(8000).Should().BeFalse();
    }

    [Fact]
    public void StopAdmin_Should_Delegate_To_FrankenPHPHelper()
    {
        var franken = Substitute.For<IFrankenPHPHelper>();
        var updater = Substitute.For<IAdminUpdateHelper>();
        franken.StopFrankenPHP(Arg.Any<string>()).Returns(true);

        var helper = new AdminHelper(franken, updater);
        helper.StopAdmin().Should().BeTrue();
        franken.Received(1).StopFrankenPHP(Arg.Is<string>(s => s.EndsWith(".admin_pid")));
    }
}
