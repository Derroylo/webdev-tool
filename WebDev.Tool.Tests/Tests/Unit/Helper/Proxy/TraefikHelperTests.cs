using FluentAssertions;
using NSubstitute;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Proxy;
using WebDev.Tool.Tests.Helpers;

namespace WebDev.Tool.Tests.Tests.Unit.Helper.Proxy;

[Trait("Category", "Unit")]
public class TraefikHelperTests
{
    private static (TraefikHelper Helper, IPathHelper Path, IEnvironmentHelper Env, IDockerHelper Docker, IDockerComposeHelper Compose, IExecCommand Exec, Configuration Config) CreateSut(
        string rootDir,
        string workspaceDir,
        bool inDevContainer = false)
    {
        var path = Substitute.For<IPathHelper>();
        var env = Substitute.For<IEnvironmentHelper>();
        var docker = Substitute.For<IDockerHelper>();
        var compose = Substitute.For<IDockerComposeHelper>();
        var exec = Substitute.For<IExecCommand>();

        env.IsRunningInDevContainer().Returns(inDevContainer);
        path.GetRootDirectory().Returns(rootDir);
        path.GetWorkspacePath(Arg.Any<bool>()).Returns(workspaceDir);

        var config = new Configuration();
        config.Workspaces["main"] = new WorkspaceEntryConfiguration { Name = "Main" };
        var state = new ConfigState { AppConfig = config, ConfigFileExists = true, ConfigFileValid = true };

        var generalConfig = new GeneralConfig(path, env, state);
        var workspacesConfig = new WorkspacesConfig(path, env, state);
        var servicesConfig = new ServicesConfig(path, env, state);

        var helper = new TraefikHelper(path, env, generalConfig, workspacesConfig, servicesConfig, docker, compose, exec);
        return (helper, path, env, docker, compose, exec, config);
    }

    [Fact]
    public void UsesGlobalTraefik_Should_Return_False_When_ComposeFile_Missing()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, compose, _, _) = CreateSut(temp.Path, temp.Path);
        compose.GetFile().Returns(Path.Combine(temp.Path, "missing.yml"));

        helper.UsesGlobalTraefik().Should().BeFalse();
    }

    [Fact]
    public void UsesGlobalTraefik_Should_Return_False_When_Traefik_Service_Exists_In_Compose()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml", "services:\n  traefik:\n    image: traefik:v3\n");
        var (helper, _, _, _, compose, _, _) = CreateSut(temp.Path, temp.Path);
        compose.GetFile().Returns(composeFile);
        compose.GetServices(composeFile).Returns(new Dictionary<string, Dictionary<string, string>>
        {
            ["traefik"] = new() { ["image"] = "traefik:v3" }
        });

        helper.UsesGlobalTraefik().Should().BeFalse();
    }

    [Fact]
    public void UsesGlobalTraefik_Should_Return_True_When_No_Traefik_Service_In_Compose()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile("docker-compose.yml", "services:\n  web:\n    image: nginx\n");
        var (helper, _, _, _, compose, _, _) = CreateSut(temp.Path, temp.Path);
        compose.GetFile().Returns(composeFile);
        compose.GetServices(composeFile).Returns(new Dictionary<string, Dictionary<string, string>>
        {
            ["web"] = new() { ["image"] = "nginx" }
        });

        helper.UsesGlobalTraefik().Should().BeTrue();
    }

    [Fact]
    public void EnsureGlobalTraefikRunning_Should_Return_True_Immediately_Inside_DevContainer()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path, inDevContainer: true);

        helper.EnsureGlobalTraefikRunning().Should().BeTrue();
        exec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
    }

    [Fact]
    public void EnsureGlobalTraefikRunning_Should_Start_Existing_Stopped_Container()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);

        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker network ls"))).Returns("net123");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -aq -f name="))).Returns("stopped123");

        helper.EnsureGlobalTraefikRunning(debug: true).Should().BeTrue();

        exec.Received(1).Exec("docker start webdev-proxy");
        exec.DidNotReceive().Exec(Arg.Is<string>(s => s.StartsWith("docker run")));
    }

    [Fact]
    public void EnsureGlobalTraefikRunning_Should_Run_New_Container_When_None_Exists()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);

        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker network ls"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -aq -f name="))).Returns("");

        helper.EnsureGlobalTraefikRunning(debug: true).Should().BeTrue();

        exec.Received(1).Exec("docker network create webdev-proxy");
        exec.Received(1).Exec(Arg.Is<string>(s => s.StartsWith("docker run -d --name webdev-proxy") && s.Contains("traefik:latest")));
        File.Exists(Path.Combine(temp.Path, "traefik", "traefik.yml")).Should().BeTrue();
    }

    [Fact]
    public void StopGlobalTraefik_Should_Handle_DevContainer_NotRunning_Success_And_Failure()
    {
        using var temp = new TempDirectory();

        // Inside devcontainer -> no-op
        var (dcHelper, _, _, _, _, dcExec, _) = CreateSut(temp.Path, temp.Path, inDevContainer: true);
        dcHelper.StopGlobalTraefik().Should().BeTrue();
        dcExec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());

        // Not running
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);
        exec.Exec(Arg.Is<string>(s => s.Contains("docker ps -q"))).Returns("");
        helper.StopGlobalTraefik().Should().BeTrue();

        // Running + stop succeeds
        exec.Exec(Arg.Is<string>(s => s.Contains("docker ps -q"))).Returns("cid1");
        exec.ExecWithExitCode("docker stop webdev-proxy").Returns((0, "webdev-proxy"));
        helper.StopGlobalTraefik(debug: true).Should().BeTrue();

        // Running + stop fails
        exec.ExecWithExitCode("docker stop webdev-proxy").Returns((1, "permission denied"));
        helper.StopGlobalTraefik(debug: true).Should().BeFalse();
    }

    [Fact]
    public void StopGlobalTraefikIfUnused_Should_Keep_Running_When_Other_Project_Is_Connected()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);

        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("proxy1");
        exec.Exec(Arg.Is<string>(s => s.Contains("-f network=webdev-proxy")))
            .Returns(string.Join("\n",
                "webdev-proxy|",
                "projA-app|proja",
                "projB-app|projb"));

        helper.StopGlobalTraefikIfUnused("proja", debug: true).Should().BeTrue();

        exec.DidNotReceive().ExecWithExitCode("docker stop webdev-proxy");
    }

    [Fact]
    public void StopGlobalTraefikIfUnused_Should_Stop_When_Only_Proxy_And_Stopping_Project_Are_Connected()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);

        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("proxy1");
        exec.Exec(Arg.Is<string>(s => s.Contains("-f network=webdev-proxy")))
            .Returns(string.Join("\n",
                "webdev-proxy|",
                "projA-app|proja",
                "projA-mailpit|proja"));
        exec.ExecWithExitCode("docker stop webdev-proxy").Returns((0, "webdev-proxy"));

        helper.StopGlobalTraefikIfUnused("proja", debug: true).Should().BeTrue();

        exec.Received(1).ExecWithExitCode("docker stop webdev-proxy");
    }

    [Fact]
    public void StopGlobalTraefikIfUnused_Should_Be_NoOp_In_DevContainer_Or_When_Not_Running()
    {
        using var temp = new TempDirectory();

        var (dcHelper, _, _, _, _, dcExec, _) = CreateSut(temp.Path, temp.Path, inDevContainer: true);
        dcHelper.StopGlobalTraefikIfUnused("proja").Should().BeTrue();
        dcExec.DidNotReceive().Exec(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());

        var (helper, _, _, _, _, exec, _) = CreateSut(temp.Path, temp.Path);
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("");
        helper.StopGlobalTraefikIfUnused("proja").Should().BeTrue();
        exec.DidNotReceive().ExecWithExitCode(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<int>());
    }

    [Fact]
    public void RemoveProjectTraefikConfig_Should_Delete_Dynamic_Config_File_If_Exists()
    {
        using var temp = new TempDirectory();
        var dynamicFile = temp.WriteFile("traefik/dynamic/myproj.yml", "http: {}");
        var (helper, _, _, _, _, _, _) = CreateSut(temp.Path, temp.Path);

        helper.RemoveProjectTraefikConfig("", debug: false);
        File.Exists(dynamicFile).Should().BeTrue();

        helper.RemoveProjectTraefikConfig("myproj", debug: true);
        File.Exists(dynamicFile).Should().BeFalse();
    }

    [Fact]
    public void CreateTraefikConfig_Global_Should_Write_Project_Dynamic_Yaml_With_Routes_Workspaces_And_Certs()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile(".devcontainer/docker-compose.yml", "services:\n  web:\n    image: nginx\n");
        var (helper, _, _, docker, compose, exec, config) = CreateSut(temp.Path, temp.Path);

        compose.GetFile().Returns(composeFile);
        compose.GetServices(composeFile).Returns(new Dictionary<string, Dictionary<string, string>>
        {
            ["web"] = new() { ["image"] = "nginx" }
        });
        docker.GetProjectName().Returns("shop");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker network ls"))).Returns("net1");
        exec.Exec(Arg.Is<string>(s => s.StartsWith("docker ps -q -f status=running"))).Returns("proxy1");

        config.Config.Proxy.Domain = "dev.localhost";
        config.Config.Proxy.SubDomain = "shop";
        config.Workspaces["api"] = new WorkspaceEntryConfiguration { Name = "API", SubDomains = ["api", "admin"] };
        config.Services["mailpit"] = new ServiceEntryConfiguration { Name = "Mailpit", Active = true, SubDomain = "mail", Port = 8025 };
        config.Services["inactive"] = new ServiceEntryConfiguration { Name = "Inactive", Active = false, SubDomain = "off", Port = 9000 };
        config.Services["noport"] = new ServiceEntryConfiguration { Name = "NoPort", Active = true, SubDomain = "np", Port = 0 };
        config.Services["traefik"] = new ServiceEntryConfiguration { Name = "Traefik", Active = true, SubDomain = "traefik", Port = 8080 };

        helper.CreateTraefikConfig(debug: true).Should().BeTrue();

        var outFile = Path.Combine(temp.Path, "traefik", "dynamic", "shop.yml");
        File.Exists(outFile).Should().BeTrue();
        var yaml = File.ReadAllText(outFile);

        yaml.Should().Contain("shop-mailpit");
        yaml.Should().Contain("Host(`mail.shop.dev.localhost`)");
        yaml.Should().Contain("http://shop-mailpit:8025");
        yaml.Should().Contain("shop-devcontainer");
        yaml.Should().Contain("Host(`api.shop.dev.localhost`)");
        yaml.Should().Contain("Host(`admin.shop.dev.localhost`)");
        yaml.Should().NotContain("inactive");
        yaml.Should().NotContain("noport");
        yaml.Should().NotContain("shop-traefik");
        yaml.Should().NotContain("defaultCertificate"); // global mode uses SNI, no default store
        exec.Received(1).Exec(Arg.Is<string>(s => s.Contains("alpine/mkcert")));
    }

    [Fact]
    public void CreateTraefikConfig_PerProject_Should_Write_Local_Dynamic_Yaml_With_DefaultStore_And_Skip_Existing_Certs()
    {
        using var temp = new TempDirectory();
        var composeFile = temp.WriteFile(".devcontainer/docker-compose.yml", "services:\n  traefik:\n    image: traefik:v3\n");
        temp.WriteFile(".devcontainer/traefik/certs/_wildcard.app.dev.localhost.pem", "cert");
        temp.WriteFile(".devcontainer/traefik/certs/_wildcard.app.dev.localhost-key.pem", "key");

        var (helper, _, _, _, compose, exec, config) = CreateSut(temp.Path, temp.Path);
        compose.GetFile().Returns(composeFile);
        compose.GetServices(composeFile).Returns(new Dictionary<string, Dictionary<string, string>>
        {
            ["traefik"] = new() { ["image"] = "traefik:v3" }
        });

        config.Config.Proxy.Domain = "dev.localhost";
        config.Config.Proxy.SubDomain = "app";
        config.Services["mailpit"] = new ServiceEntryConfiguration { Name = "Mailpit", Active = true, SubDomain = "mail", Port = 8025 };

        helper.CreateTraefikConfig(debug: true).Should().BeTrue();

        var outFile = Path.Combine(temp.Path, ".devcontainer", "traefik", "config", "dynamic.yml");
        File.Exists(outFile).Should().BeTrue();
        var yaml = File.ReadAllText(outFile);

        yaml.Should().Contain("defaultCertificate");
        yaml.Should().Contain("Host(`devcontainer.dev.localhost`)");
        yaml.Should().Contain("Host(`mail.app.dev.localhost`) || Host(`mail.dev.localhost`)");
        exec.DidNotReceive().Exec(Arg.Is<string>(s => s.Contains("alpine/mkcert")));
    }

    [Fact]
    public void RecreateCertificates_Should_Fail_Without_Domain_And_Recreate_When_Configured()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, compose, exec, config) = CreateSut(temp.Path, temp.Path);
        compose.GetFile().Returns(Path.Combine(temp.Path, "missing.yml"));

        // Missing domain/subdomain
        config.Config.Proxy.Domain = "";
        config.Config.Proxy.SubDomain = "";
        helper.RecreateCertificates().Should().BeFalse();

        // Configured domain + recreateRootCa deletes old rootCA and wildcard certs, then calls mkcert
        config.Config.Proxy.Domain = "dev.localhost";
        config.Config.Proxy.SubDomain = "demo";
        var rootCert = temp.WriteFile("certs/rootCA.pem", "old-root");
        var rootKey = temp.WriteFile("certs/rootCA-key.pem", "old-key");
        var certFile = temp.WriteFile(".devcontainer/traefik/certs/_wildcard.demo.dev.localhost.pem", "old-cert");
        var keyFile = temp.WriteFile(".devcontainer/traefik/certs/_wildcard.demo.dev.localhost-key.pem", "old-key");

        exec.When(x => x.Exec(Arg.Is<string>(s => s.Contains("alpine/mkcert"))))
            .Do(_ =>
            {
                File.WriteAllText(certFile, "new-cert");
                File.WriteAllText(keyFile, "new-key");
            });

        helper.RecreateCertificates(recreateRootCa: true, debug: true).Should().BeTrue();
        File.Exists(rootCert).Should().BeFalse();
        File.Exists(rootKey).Should().BeFalse();
        File.ReadAllText(certFile).Should().Be("new-cert");
    }

    [Fact]
    public void RootCaExists_And_GetRootCaCertPath_Should_Reflect_Files_On_Disk()
    {
        using var temp = new TempDirectory();
        var (helper, _, _, _, _, _, _) = CreateSut(temp.Path, temp.Path);

        helper.GetRootCaCertPath().Should().Be(Path.Combine(temp.Path, "certs", "rootCA.pem"));
        helper.RootCaExists().Should().BeFalse();

        temp.WriteFile("certs/rootCA.pem", "cert");
        helper.RootCaExists().Should().BeTrue();
    }
}
