using FluentAssertions;
using NSubstitute;
using Spectre.Console.Cli;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Commands.tasks;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Workspaces;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class TaskCommandsTests
{
    private static CommandContext CreateContext(object? data)
        => new([], Substitute.For<IRemainingArguments>(), "task", data);

    private static (ConfigState State, TasksConfig TasksConfig, GeneralConfig GeneralConfig, WorkspacesConfig WorkspacesConfig) CreateConfigs(
        IPathHelper pathHelper,
        IEnvironmentHelper envHelper,
        Configuration config)
    {
        var state = new ConfigState
        {
            AppConfig = config,
            ConfigFileExists = true,
            ConfigFileValid = true
        };
        return (
            state,
            new TasksConfig(pathHelper, envHelper, state),
            new GeneralConfig(pathHelper, envHelper, state),
            new WorkspacesConfig(pathHelper, envHelper, state)
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void RunTask_Should_Do_Nothing_When_No_TaskName_Provided(string? taskName)
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var exec = Substitute.For<IExecCommand>();
        var (_, tasksConfig, _, _) = CreateConfigs(path, env, new Configuration());

        var cmd = new RunTaskCommand(debug, env, tasksConfig, exec);
        var exitCode = cmd.Execute(CreateContext(taskName), new RunTaskCommand.Settings { RunInitCommands = true });

        exitCode.Should().Be(0);
        exec.DidNotReceive().ExecWithDirectOutput(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>());
    }

    [Fact]
    public void RunTask_Should_Do_Nothing_When_Task_Not_Found()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var exec = Substitute.For<IExecCommand>();
        var (_, tasksConfig, _, _) = CreateConfigs(path, env, new Configuration());

        var cmd = new RunTaskCommand(debug, env, tasksConfig, exec);
        var exitCode = cmd.Execute(CreateContext("unknown-task"), new RunTaskCommand.Settings { RunInitCommands = true });

        exitCode.Should().Be(0);
        exec.DidNotReceive().ExecWithDirectOutput(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>());
    }

    [Theory]
    [InlineData(TaskMode.DevContainer, false, false)]
    [InlineData(TaskMode.DevContainer, true, true)]
    [InlineData(TaskMode.Local, true, false)]
    [InlineData(TaskMode.Local, false, true)]
    [InlineData(TaskMode.All, true, true)]
    [InlineData(TaskMode.All, false, true)]
    public void RunTask_Should_Respect_TaskMode_For_Current_Environment(TaskMode mode, bool isInDevContainer, bool shouldExecute)
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var exec = Substitute.For<IExecCommand>();

        env.IsRunningInDevContainer().Returns(isInDevContainer);

        var config = new Configuration();
        config.Tasks["build"] = new TaskEntryConfiguration
        {
            Name = "Build",
            Mode = mode,
            Init = ["echo init"]
        };
        var (_, tasksConfig, _, _) = CreateConfigs(path, env, config);

        var cmd = new RunTaskCommand(debug, env, tasksConfig, exec);
        var exitCode = cmd.Execute(CreateContext("build"), new RunTaskCommand.Settings { RunInitCommands = true });

        exitCode.Should().Be(0);
        if (shouldExecute)
        {
            exec.Received(1).ExecWithDirectOutput("echo init", true, true);
        }
        else
        {
            exec.DidNotReceive().ExecWithDirectOutput(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>());
        }
    }

    [Fact]
    public void RunTask_Should_Execute_Selected_Sections_In_Order()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var exec = Substitute.For<IExecCommand>();

        var executed = new List<string>();
        exec.When(x => x.ExecWithDirectOutput(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>()))
            .Do(call => executed.Add(call.ArgAt<string>(0)));

        var config = new Configuration();
        config.Tasks["setup"] = new TaskEntryConfiguration
        {
            Name = "Setup",
            Mode = TaskMode.All,
            Init = ["cmd-init-1", "cmd-init-2"],
            Create = ["cmd-create-1"],
            Start = ["cmd-start-1"]
        };
        var (_, tasksConfig, _, _) = CreateConfigs(path, env, config);

        var cmd = new RunTaskCommand(debug, env, tasksConfig, exec);
        var exitCode = cmd.Execute(CreateContext("setup"), new RunTaskCommand.Settings
        {
            RunInitCommands = true,
            RunCreateCommands = false,
            RunStartCommands = true
        });

        exitCode.Should().Be(0);
        executed.Should().Equal("cmd-init-1", "cmd-init-2", "cmd-start-1");
    }

    [Fact]
    public void RunTasks_Should_Skip_OnlyMain_Tasks_When_IsNotMain_Is_Set()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var workspaceHelper = Substitute.For<IWorkspaceHelper>();
        var exec = Substitute.For<IExecCommand>();

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        config.Tasks["main-only"] = new TaskEntryConfiguration { Name = "MainOnly", OnlyMain = true, Init = ["echo main"] };
        config.Tasks["all-ws"] = new TaskEntryConfiguration { Name = "AllWs", OnlyMain = false, Init = ["echo all"] };

        var (_, tasksConfig, generalConfig, workspacesConfig) = CreateConfigs(path, env, config);

        var cmd = new RunTasksCommand(debug, env, path, tasksConfig, generalConfig, workspacesConfig, workspaceHelper, exec);
        var exitCode = cmd.Execute(CreateContext("init"), new RunTasksCommand.Settings { IsNotMain = true });

        exitCode.Should().Be(0);
        exec.DidNotReceive().ExecWithDirectOutput("echo main", Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>());
        exec.Received(1).ExecWithDirectOutput("echo all", false, true);
    }

    [Fact]
    public void RunTasks_Create_Should_Run_Once_And_Skip_When_CreateDoneLock_Exists()
    {
        using var temp = new TempDirectory();
        temp.CreateSubDirectory(".devcontainer");

        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var workspaceHelper = Substitute.For<IWorkspaceHelper>();
        var exec = Substitute.For<IExecCommand>();

        env.IsRunningInDevContainer().Returns(true);
        path.GetWorkspacePath(true).Returns(temp.Path);

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        config.Tasks["db"] = new TaskEntryConfiguration { Name = "DB", Create = ["echo seed"] };

        var (_, tasksConfig, generalConfig, workspacesConfig) = CreateConfigs(path, env, config);
        var cmd = new RunTasksCommand(debug, env, path, tasksConfig, generalConfig, workspacesConfig, workspaceHelper, exec);

        // First run executes create command and creates .createDoneLock
        cmd.Execute(CreateContext("create"), new RunTasksCommand.Settings()).Should().Be(0);
        exec.Received(1).ExecWithDirectOutput("echo seed", false, true);
        File.Exists(Path.Combine(temp.Path, ".devcontainer", ".createDoneLock")).Should().BeTrue();

        // Second run skips create command because lock exists
        exec.ClearReceivedCalls();
        cmd.Execute(CreateContext("create"), new RunTasksCommand.Settings()).Should().Be(0);
        exec.DidNotReceive().ExecWithDirectOutput("echo seed", Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<bool>());
    }

    [Fact]
    public void RunTasks_Should_Return_Error_When_Workspace_Validation_Fails_During_FanOut()
    {
        var debug = Substitute.For<IDebugOutputHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var path = Substitute.For<IPathHelper>();
        var workspaceHelper = Substitute.For<IWorkspaceHelper>();
        var exec = Substitute.For<IExecCommand>();

        workspaceHelper.ValidateWorkspaceConfigurations().Returns(false);

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        config.Workspaces["api"] = new WorkspaceEntryConfiguration { Name = "API", Folder = "api" };

        var (_, tasksConfig, generalConfig, workspacesConfig) = CreateConfigs(path, env, config);
        var cmd = new RunTasksCommand(debug, env, path, tasksConfig, generalConfig, workspacesConfig, workspaceHelper, exec);

        var exitCode = cmd.Execute(CreateContext("start"), new RunTasksCommand.Settings());

        exitCode.Should().Be(1);
    }

    [Fact]
    public void RunTasks_Init_Should_Write_Workspace_FanOut_Commands_With_Secrets_Load()
    {
        using var temp = new TempDirectory();
        temp.CreateSubDirectory("workspaces/api");

        var tasksFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".workspaces_tasks");
        if (File.Exists(tasksFile)) File.Delete(tasksFile);

        try
        {
            var debug = Substitute.For<IDebugOutputHelper>();
            var env = Substitute.For<IEnvironmentHelper>();
            var path = Substitute.For<IPathHelper>();
            var workspaceHelper = Substitute.For<IWorkspaceHelper>();
            var exec = Substitute.For<IExecCommand>();

            env.IsRunningInDevContainer().Returns(false);
            path.GetWorkspacePath(false).Returns(temp.Path);
            workspaceHelper.ValidateWorkspaceConfigurations().Returns(true);

            var config = new Configuration();
            config.Config.WorkspaceFolder = "workspaces";
            config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
            config.Workspaces["api"] = new WorkspaceEntryConfiguration { Name = "API", Folder = "api" };
            config.Workspaces["missing"] = new WorkspaceEntryConfiguration { Name = "Missing", Folder = "does-not-exist" };

            var (_, tasksConfig, generalConfig, workspacesConfig) = CreateConfigs(path, env, config);
            var cmd = new RunTasksCommand(debug, env, path, tasksConfig, generalConfig, workspacesConfig, workspaceHelper, exec);

            var exitCode = cmd.Execute(CreateContext("init"), new RunTasksCommand.Settings());

            exitCode.Should().Be(0);
            File.Exists(tasksFile).Should().BeTrue();
            var lines = File.ReadAllLines(tasksFile);
            lines.Should().HaveCount(1);
            lines[0].Should().Contain("cd \"$ORIG_DIR/workspaces/api\"");
            lines[0].Should().Contain("secrets load --no-header --not-main");
            lines[0].Should().Contain("tasks init --not-main --no-header");
        }
        finally
        {
            if (File.Exists(tasksFile)) File.Delete(tasksFile);
        }
    }
}
