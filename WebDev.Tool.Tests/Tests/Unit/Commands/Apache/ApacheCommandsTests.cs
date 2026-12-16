using FluentAssertions;
using NSubstitute;
using Spectre.Console.Cli;
using WebDev.Tool.Commands.Apache;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Tests.Tests.Unit.Commands.Apache;

[Trait("Category", "Unit")]
public class ApacheCommandsTests
{
    private static CommandContext CreateContext(string name)
        => new([], Substitute.For<IRemainingArguments>(), name, null);

    [Fact]
    public void ApacheStartCommand_Should_Execute_Apachectl_Start()
    {
        var exec = Substitute.For<IExecCommand>();
        var cmd = new ApacheStartCommand(Substitute.For<IDebugOutputHelper>(), exec);

        cmd.Execute(CreateContext("start"), new ApacheStartCommand.Settings()).Should().Be(0);
        exec.Received(1).Exec(Arg.Is<string>(s => s.Contains("apachectl") && s.Contains("start")));
    }

    [Fact]
    public void ApacheStopCommand_Should_Execute_Apachectl_Stop()
    {
        var exec = Substitute.For<IExecCommand>();
        var cmd = new ApacheStopCommand(Substitute.For<IDebugOutputHelper>(), exec);

        cmd.Execute(CreateContext("stop"), new ApacheStopCommand.Settings()).Should().Be(0);
        exec.Received(1).Exec(Arg.Is<string>(s => s.Contains("apachectl") && s.Contains("stop")));
    }

    [Fact]
    public void ApacheRestartCommand_Should_Execute_Apachectl_Restart()
    {
        var exec = Substitute.For<IExecCommand>();
        var cmd = new ApacheRestartCommand(Substitute.For<IDebugOutputHelper>(), exec);

        cmd.Execute(CreateContext("restart"), new ApacheRestartCommand.Settings()).Should().Be(0);
        exec.Received(1).Exec(Arg.Is<string>(s => s.Contains("apachectl") && s.Contains("restart")));
    }

    [Fact]
    public void ApacheStatusCommand_Should_Execute_Status_Check()
    {
        var exec = Substitute.For<IExecCommand>();
        exec.Exec(Arg.Any<string>()).Returns("apache2 is running");
        var cmd = new ApacheStatusCommand(Substitute.For<IDebugOutputHelper>(), exec);

        cmd.Execute(CreateContext("status"), new ApacheStatusCommand.Settings()).Should().Be(0);
        exec.Received(1).Exec(Arg.Any<string>());
    }
}
