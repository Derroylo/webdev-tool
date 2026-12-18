using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.apache;
using WebDev.Tool.Helper.git;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Migration;
using WebDev.Tool.Helper.Migration.Migrations;
using WebDev.Tool.Helper.Mysql;
using WebDev.Tool.Helper.Workspaces;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit;

[Trait("Category", "Unit")]
public class WorkspaceAndMigrationTests
{
    [Fact]
    public void WorkspaceHelper_ValidateWorkspaces_Should_Return_False_When_No_Workspaces_Configured()
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var state = new ConfigState { AppConfig = new Configuration() };
        var workspaces = new WorkspacesConfig(path, env, state);
        var general = new GeneralConfig(path, env, state);

        var helper = new WorkspaceHelper(
            workspaces, general,
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.ValidateWorkspaces().Should().BeFalse();
    }

    [Fact]
    public void WorkspaceHelper_ValidateWorkspaces_Should_Return_True_When_Only_Main_Workspace_Exists()
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        var state = new ConfigState { AppConfig = config };
        var workspaces = new WorkspacesConfig(path, env, state);
        var general = new GeneralConfig(path, env, state);

        var helper = new WorkspaceHelper(
            workspaces, general,
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.ValidateWorkspaces().Should().BeTrue();
    }

    [Fact]
    public void WorkspaceHelper_ValidateWorkspaces_Should_Return_False_When_SubWorkspace_Folder_Missing_And_No_Repo()
    {
        using var temp = new TempDirectory();
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        config.Workspaces["api"] = new WorkspaceEntryConfiguration { Name = "API", Folder = "./missing-api", Repository = "" };
        var state = new ConfigState { AppConfig = config };

        var helper = new WorkspaceHelper(
            new WorkspacesConfig(path, env, state),
            new GeneralConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.ValidateWorkspaces().Should().BeFalse();
    }

    [Fact]
    public void WorkspaceHelper_ValidateWorkspaceConfigurations_Should_Accept_Valid_And_Reject_Invalid_SubWorkspace_Yaml()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("workspaces/valid-ws/.devcontainer/webdev.yml", "php:\n  version: \"8.3\"\n");
        temp.WriteFile("workspaces/bad-ws/.devcontainer/webdev.yml", "php:\n  version: [unclosed");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var config = new Configuration();
        config.Config.WorkspaceFolder = temp.Path;
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        config.Workspaces["valid"] = new WorkspaceEntryConfiguration { Name = "Valid", Folder = "workspaces/valid-ws" };
        var state = new ConfigState { AppConfig = config };

        var helper = new WorkspaceHelper(
            new WorkspacesConfig(path, env, state),
            new GeneralConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.ValidateWorkspaceConfigurations().Should().BeTrue();

        config.Workspaces["bad"] = new WorkspaceEntryConfiguration { Name = "Bad", Folder = "workspaces/bad-ws" };
        helper.ValidateWorkspaceConfigurations().Should().BeFalse();
    }

    [Fact]
    public void WorkspaceHelper_PrepareWorkspaces_Should_Create_Vhost_Files_For_Main_And_Multiple_SubDomains()
    {
        using var temp = new TempDirectory();
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var config = new Configuration();
        config.Config.WorkspaceFolder = "workspaces";
        config.Config.Proxy.Domain = "dev.localhost";
        config.Config.Proxy.SubDomain = "myproj";
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main", DocRoot = "public" };
        config.Workspaces["api"] = new WorkspaceEntryConfiguration
        {
            Name = "API",
            Folder = "api",
            DocRoot = "web",
            Mode = WorkspaceMode.Vhost,
            SubDomains = ["api", "admin"]
        };
        config.Workspaces["nosub"] = new WorkspaceEntryConfiguration
        {
            Name = "NoSub",
            Folder = "nosub",
            Mode = WorkspaceMode.Vhost,
            SubDomains = []
        };
        var state = new ConfigState { AppConfig = config };

        var helper = new WorkspaceHelper(
            new WorkspacesConfig(path, env, state),
            new GeneralConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.PrepareWorkspaces().Should().BeTrue();

        var vhostDir = Path.Combine(temp.Path, ".devcontainer", "vhost");
        File.Exists(Path.Combine(vhostDir, "main.conf")).Should().BeTrue();
        File.ReadAllText(Path.Combine(vhostDir, "main.conf")).Should().Contain("ServerName myproj.dev.localhost");

        File.Exists(Path.Combine(vhostDir, "api.conf")).Should().BeTrue();
        File.ReadAllText(Path.Combine(vhostDir, "api.conf")).Should().Contain("ServerName api.myproj.dev.localhost");
        File.ReadAllText(Path.Combine(vhostDir, "api.conf")).Should().Contain("DocumentRoot /var/www/html/workspaces/api/web");

        File.Exists(Path.Combine(vhostDir, "admin.conf")).Should().BeTrue();
        File.ReadAllText(Path.Combine(vhostDir, "admin.conf")).Should().Contain("ServerName admin.myproj.dev.localhost");
        File.ReadAllText(Path.Combine(vhostDir, "admin.conf")).Should().Contain("DocumentRoot /var/www/html/workspaces/api/web");
    }

    [Fact]
    public void WorkspaceHelper_PrepareWorkspaces_Should_Return_False_When_Vhost_Dir_Cannot_Be_Created()
    {
        using var temp = new TempDirectory();
        // Create a file where the vhost directory should be so Directory.CreateDirectory fails
        temp.WriteFile(".devcontainer/vhost", "blocking-file");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        var state = new ConfigState { AppConfig = config };

        var helper = new WorkspaceHelper(
            new WorkspacesConfig(path, env, state),
            new GeneralConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            Substitute.For<IGitHelper>(),
            Substitute.For<IApacheHelper>(),
            path, env);

        helper.PrepareWorkspaces().Should().BeFalse();
    }

    [Fact]
    public void RemoveAllowPreReleasesMigration_Should_Support_DryRun_Apply_And_Be_Idempotent()
    {
        using var temp = new TempDirectory();
        var devContainerDir = temp.CreateSubDirectory(".devcontainer");
        var webdevFile = temp.WriteFile(".devcontainer/webdev.yml", "php:\n  version: \"8.3\"\nallowPreReleases: true\n");

        var migration = new RemoveAllowPreReleasesMigration();

        // DryRun detects change but does not modify file
        var dryCtx = new MigrationContext
        {
            WorkspaceName = "main",
            WorkspacePath = temp.Path,
            DryRun = true
        };
        migration.Apply(dryCtx).Should().BeTrue();
        dryCtx.Changes.Should().NotBeEmpty();
        File.ReadAllText(webdevFile).Should().Contain("allowPreReleases");

        // Real apply removes the line
        var applyCtx = new MigrationContext
        {
            WorkspaceName = "main",
            WorkspacePath = temp.Path,
            DryRun = false
        };
        migration.Apply(applyCtx).Should().BeTrue();
        File.ReadAllText(webdevFile).Should().NotContain("allowPreReleases");

        // Second apply is a no-op (idempotent)
        var secondCtx = new MigrationContext
        {
            WorkspaceName = "main",
            WorkspacePath = temp.Path,
            DryRun = false
        };
        migration.Apply(secondCtx).Should().BeFalse();
    }

    [Fact]
    public void MigrationHelper_RunMigrations_DryRun_Should_Not_Modify_Files()
    {
        using var temp = new TempDirectory();
        var webdevFile = temp.WriteFile(".devcontainer/webdev.yml", "allowPreReleases: true\n");

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        configHelper.ReadConfigFile();

        var mysql = Substitute.For<IMysqlHelper>();
        mysql.GetDatabaseServices(Arg.Any<string>()).Returns([]);
        mysql.BackupWorkspaceDatabases(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()).Returns([]);

        var migrationHelper = new MigrationHelper(
            path, env,
            new GeneralConfig(path, env, state),
            new WorkspacesConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            mysql,
            Substitute.For<IExecCommand>());

        migrationHelper.RunMigrations(dryRun: true, debug: false);
        File.ReadAllText(webdevFile).Should().Contain("allowPreReleases");

        migrationHelper.RunMigrations(dryRun: false, debug: false);
        File.ReadAllText(webdevFile).Should().NotContain("allowPreReleases");
    }

    [Fact]
    public void GlobalTraefikAndPortsMigration_Should_Migrate_Compose_WebdevYml_DevContainerJson_And_TraefikDir()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile(".devcontainer/docker-compose.yml",
            """
            services:
              traefik:
                image: traefik:v3
                ports:
                  - "80:80"
                  - "443:443"
              devcontainer:
                image: php:8.3
                container_name: "${COMPOSE_PROJECT_NAME:-proj}-devcontainer"
                ports:
                  - "8080:8080"
              mysql:
                image: mysql:8.0
                ports:
                  - "3306:3306"
              mailpit:
                image: axllent/mailpit
                ports:
                  - "8025:8025"
                  - "1025:1025"
              redis:
                image: redis:7
                ports:
                  - "6379:6379"
            """);

        var webdevFile = temp.WriteFile(".devcontainer/webdev.yml",
            """
            services:
              traefik:
                name: Traefik
                active: true
                subdomain: traefik
                port: 8080
              mailpit:
                name: Mailpit
                active: true
                subdomain: mail
                port: 8025
            """);

        var devContainerJson = temp.WriteFile(".devcontainer/devcontainer.json",
            """
            {
              "name": "Legacy Project",
              "forwardPorts": [8080, 3306],
              "service": "devcontainer"
            }
            """);

        var localTraefikDir = temp.CreateSubDirectory(".devcontainer/traefik");
        temp.WriteFile(".devcontainer/traefik/traefik.yml", "api: {}");

        var migration = new GlobalTraefikAndPortsMigration();

        // 1. DryRun reports changes without modifying files
        var dryCtx = new MigrationContext { WorkspaceName = "main", WorkspacePath = temp.Path, DryRun = true };
        migration.Apply(dryCtx).Should().BeTrue();
        dryCtx.Changes.Should().NotBeEmpty();
        Directory.Exists(localTraefikDir).Should().BeTrue();
        File.ReadAllText(composeFile).Should().Contain("traefik:");

        // 2. Real Apply migrates everything
        var applyCtx = new MigrationContext { WorkspaceName = "main", WorkspacePath = temp.Path, DryRun = false };
        migration.Apply(applyCtx).Should().BeTrue();

        var migratedCompose = File.ReadAllText(composeFile);
        migratedCompose.Should().NotContain("traefik:");
        migratedCompose.Should().Contain("webdev-proxy");
        migratedCompose.Should().Contain("WEBDEV_MYSQL_PORT");
        migratedCompose.Should().Contain("WEBDEV_MAILPIT_SMTP_PORT");
        migratedCompose.Should().Contain("WEBDEV_REDIS_PORT");
        Directory.Exists(localTraefikDir).Should().BeFalse();

        // 3. Second Apply is idempotent
        var secondCtx = new MigrationContext { WorkspaceName = "main", WorkspacePath = temp.Path, DryRun = false };
        migration.Apply(secondCtx).Should().BeFalse();
        secondCtx.Changes.Should().BeEmpty();
    }

    [Fact]
    public void MigrationHelper_RunMigrations_Should_Connect_Existing_Containers_To_Proxy_Network_When_ProjectName_Unchanged()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".devcontainer/docker-compose.yml",
            """
            name: my-project_devcontainer
            services:
              traefik:
                image: traefik:v3
                ports:
                  - "80:80"
              devcontainer:
                image: php:8.3
                ports:
                  - "8080:8080"
              mailpit:
                image: axllent/mailpit
                ports:
                  - "8025:8025"
            """);

        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        env.IsRunningInDevContainer().Returns(false);
        path.GetWorkspacePath(false).Returns(temp.Path);

        var state = new ConfigState();
        var configHelper = new ConfigHelper(path, env, state);
        configHelper.ReadConfigFile();

        var mysql = Substitute.For<IMysqlHelper>();
        mysql.GetDatabaseServices(Arg.Any<string>()).Returns([]);
        mysql.BackupWorkspaceDatabases(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()).Returns([]);
        mysql.FindContainerId("my-project_devcontainer", "devcontainer").Returns("cid-app");
        mysql.FindContainerId("my-project_devcontainer", "mailpit").Returns("cid-mailpit");

        var exec = Substitute.For<IExecCommand>();
        exec.Exec("docker network ls -q -f name=^webdev-proxy$").Returns("");
        exec.Exec(Arg.Is<string>(c => c.Contains("docker inspect") && c.Contains("cid-app"))).Returns("webdev-network ");
        exec.Exec(Arg.Is<string>(c => c.Contains("docker inspect") && c.Contains("cid-mailpit"))).Returns("webdev-network webdev-proxy ");
        exec.ExecWithExitCode(Arg.Any<string>()).Returns((0, ""));

        var migrationHelper = new MigrationHelper(
            path, env,
            new GeneralConfig(path, env, state),
            new WorkspacesConfig(path, env, state),
            Substitute.For<IDebugOutputHelper>(),
            mysql,
            exec);

        migrationHelper.RunMigrations(dryRun: false, debug: false).Should().BeTrue();

        exec.Received(1).Exec("docker network create webdev-proxy");
        exec.Received(1).ExecWithExitCode("docker network connect --alias my-project_devcontainer-devcontainer webdev-proxy cid-app");
        exec.DidNotReceive().ExecWithExitCode(Arg.Is<string>(c => c.Contains("cid-mailpit")));
    }
}
