using FluentAssertions;
using NSubstitute;
using Spectre.Console.Cli;
using WebDev.Tool.Commands.Project;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.DevContainer;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Migration;
using WebDev.Tool.Helper.Proxy;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class ProjectLifecycleCommandTests
{
    private static CommandContext CreateContext(string name = "test")
        => new([], Substitute.For<IRemainingArguments>(), name, null);

    [Fact]
    public void StartProject_Should_Return_Error_When_DevContainerJson_Is_Missing()
    {
        using var temp = new TempDirectory();
        var debug = Substitute.For<IDebugOutputHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var docker = Substitute.For<IDockerHelper>();
        var path = Substitute.For<IPathHelper>();
        var migration = Substitute.For<IMigrationHelper>();
        var traefik = Substitute.For<ITraefikHelper>();

        devContainer.IsDevContainerCliInstalled().Returns(true);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var cmd = new StartProjectCommand(debug, devContainer, docker, path, migration, traefik);
        var exitCode = cmd.Execute(CreateContext("start"), new StartProjectCommand.Settings());

        exitCode.Should().Be(1);
        docker.DidNotReceive().ValidateComposeProjectConfig();
        migration.DidNotReceive().HasPendingMigrations();
    }

    [Fact]
    public void StartProject_Should_Return_Error_When_ComposeConfig_Validation_Fails()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/devcontainer.json", "{}");

        var debug = Substitute.For<IDebugOutputHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var docker = Substitute.For<IDockerHelper>();
        var path = Substitute.For<IPathHelper>();
        var migration = Substitute.For<IMigrationHelper>();
        var traefik = Substitute.For<ITraefikHelper>();

        devContainer.IsDevContainerCliInstalled().Returns(true);
        path.GetWorkspacePath(false).Returns(temp.Path);
        migration.HasPendingMigrations().Returns(false);
        docker.ValidateComposeProjectConfig().Returns(false);

        var cmd = new StartProjectCommand(debug, devContainer, docker, path, migration, traefik);
        var exitCode = cmd.Execute(CreateContext("start"), new StartProjectCommand.Settings());

        exitCode.Should().Be(1);
        docker.DidNotReceive().GetRunningDevContainers();
    }

    [Fact]
    public void StartProject_With_Parallel_Should_Not_Stop_Running_Containers_And_Write_Up_File()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/devcontainer.json", "{}");

        var upFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".devcontainer_up");
        if (File.Exists(upFile)) File.Delete(upFile);

        try
        {
            var debug = Substitute.For<IDebugOutputHelper>();
            var devContainer = Substitute.For<IDevContainerHelper>();
            var docker = Substitute.For<IDockerHelper>();
            var path = Substitute.For<IPathHelper>();
            var migration = Substitute.For<IMigrationHelper>();
            var traefik = Substitute.For<ITraefikHelper>();

            devContainer.IsDevContainerCliInstalled().Returns(true);
            path.GetWorkspacePath(false).Returns(temp.Path);
            migration.HasPendingMigrations().Returns(false);
            docker.ValidateComposeProjectConfig().Returns(true);
            docker.GetRunningDevContainers().Returns(["other-container-1", "other-container-2"]);
            traefik.UsesGlobalTraefik().Returns(true);

            var cmd = new StartProjectCommand(debug, devContainer, docker, path, migration, traefik);
            var exitCode = cmd.Execute(CreateContext("start"), new StartProjectCommand.Settings { Parallel = true });

            exitCode.Should().Be(0);
            docker.DidNotReceive().StopContainer(Arg.Any<string>());
            traefik.DidNotReceive().StopGlobalTraefik(Arg.Any<bool>());
            File.Exists(upFile).Should().BeTrue();
            File.ReadAllText(upFile).Should().Be("devcontainer up");
        }
        finally
        {
            if (File.Exists(upFile)) File.Delete(upFile);
        }
    }

    [Fact]
    public void StartProject_Without_GlobalTraefik_Should_Stop_GlobalTraefik_And_Fail_If_Stop_Fails()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/devcontainer.json", "{}");

        var debug = Substitute.For<IDebugOutputHelper>();
        var devContainer = Substitute.For<IDevContainerHelper>();
        var docker = Substitute.For<IDockerHelper>();
        var path = Substitute.For<IPathHelper>();
        var migration = Substitute.For<IMigrationHelper>();
        var traefik = Substitute.For<ITraefikHelper>();

        devContainer.IsDevContainerCliInstalled().Returns(true);
        path.GetWorkspacePath(false).Returns(temp.Path);
        migration.HasPendingMigrations().Returns(false);
        docker.ValidateComposeProjectConfig().Returns(true);
        docker.GetRunningDevContainers().Returns([]);
        traefik.UsesGlobalTraefik().Returns(false);
        traefik.StopGlobalTraefik(true).Returns(false);

        var cmd = new StartProjectCommand(debug, devContainer, docker, path, migration, traefik);
        var exitCode = cmd.Execute(CreateContext("start"), new StartProjectCommand.Settings { Debug = true });

        exitCode.Should().Be(1);
        traefik.Received(1).StopGlobalTraefik(true);
    }

    [Fact]
    public void StartProject_With_PendingMigrations_Should_Not_Run_Migrations_Automatically()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/devcontainer.json", "{}");

        var upFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".devcontainer_up");
        if (File.Exists(upFile)) File.Delete(upFile);

        try
        {
            var debug = Substitute.For<IDebugOutputHelper>();
            var devContainer = Substitute.For<IDevContainerHelper>();
            var docker = Substitute.For<IDockerHelper>();
            var path = Substitute.For<IPathHelper>();
            var migration = Substitute.For<IMigrationHelper>();
            var traefik = Substitute.For<ITraefikHelper>();

            devContainer.IsDevContainerCliInstalled().Returns(true);
            path.GetWorkspacePath(false).Returns(temp.Path);
            migration.HasPendingMigrations().Returns(true);
            docker.ValidateComposeProjectConfig().Returns(true);
            docker.GetRunningDevContainers().Returns([]);
            traefik.UsesGlobalTraefik().Returns(true);

            var cmd = new StartProjectCommand(debug, devContainer, docker, path, migration, traefik);
            var exitCode = cmd.Execute(CreateContext("start"), new StartProjectCommand.Settings());

            exitCode.Should().Be(0);
            migration.Received(1).HasPendingMigrations();
            migration.DidNotReceive().RunMigrations(Arg.Any<bool>(), Arg.Any<bool>());
            File.Exists(upFile).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(upFile)) File.Delete(upFile);
        }
    }

    [Fact]
    public void StopProject_Should_Return_Zero_And_Do_Nothing_When_ComposeFile_Missing()
    {
        using var temp = new TempDirectory();
        var missingCompose = Path.Combine(temp.Path, "docker-compose.yml");

        var debug = Substitute.For<IDebugOutputHelper>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var docker = Substitute.For<IDockerHelper>();
        var traefik = Substitute.For<ITraefikHelper>();

        compose.GetFile().Returns(missingCompose);

        var cmd = new StopProjectCommand(debug, compose, docker, traefik);
        var exitCode = cmd.Execute(CreateContext("stop"), new StopProjectCommand.Settings());

        exitCode.Should().Be(0);
        traefik.DidNotReceive().RemoveProjectTraefikConfig(Arg.Any<string>(), Arg.Any<bool>());
        traefik.DidNotReceive().StopGlobalTraefikIfUnused(Arg.Any<string>(), Arg.Any<bool>());
    }

    [Fact]
    public void StopProject_Should_Remove_TraefikConfig_And_Write_ServicesStop_File()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml", "services: {}");
        var stopFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".services_stop");
        if (File.Exists(stopFile)) File.Delete(stopFile);

        try
        {
            var debug = Substitute.For<IDebugOutputHelper>();
            var compose = Substitute.For<IDockerComposeHelper>();
            var docker = Substitute.For<IDockerHelper>();
            var traefik = Substitute.For<ITraefikHelper>();

            compose.GetFile().Returns(composeFile);
            docker.GetProjectName().Returns("my-project");

            var cmd = new StopProjectCommand(debug, compose, docker, traefik);
            var exitCode = cmd.Execute(CreateContext("stop"), new StopProjectCommand.Settings { Debug = true });

            exitCode.Should().Be(0);
            traefik.Received(1).RemoveProjectTraefikConfig("my-project", true);
            traefik.Received(1).StopGlobalTraefikIfUnused("my-project", true);
            File.Exists(stopFile).Should().BeTrue();
            File.ReadAllText(stopFile).Should().Be($"-f {composeFile} -p my-project stop");
        }
        finally
        {
            if (File.Exists(stopFile)) File.Delete(stopFile);
        }
    }
}
