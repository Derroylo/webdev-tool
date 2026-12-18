using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spectre.Console;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper.Docker;
using WebDev.Tool.Helper.Internal;
using WebDev.Tool.Helper.Internal.Config.Sections;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Proxy;

public class TraefikHelper(
    IPathHelper _pathHelper,
    IEnvironmentHelper _environmentHelper,
    GeneralConfig _generalConfig,
    WorkspacesConfig _workspacesConfig,
    ServicesConfig _servicesConfig,
    IDockerHelper _dockerHelper,
    IDockerComposeHelper _dockerComposeHelper,
    IExecCommand _execCommand) : ITraefikHelper
{
    private const string GlobalProxyContainerName = "webdev-proxy";
    private const string GlobalProxyNetworkName = "webdev-proxy";

    private string GetGlobalTraefikDir() => Path.Combine(_pathHelper.GetRootDirectory(), "traefik");
    private string GetGlobalTraefikDynamicDir() => Path.Combine(GetGlobalTraefikDir(), "dynamic");
    private string GetGlobalTraefikCertsDir() => Path.Combine(GetGlobalTraefikDir(), "certs");

    public bool UsesGlobalTraefik()
    {
        var composeFile = _dockerComposeHelper.GetFile();
        if (!File.Exists(composeFile))
        {
            return false;
        }

        try
        {
            var services = _dockerComposeHelper.GetServices(composeFile);
            return !services.ContainsKey("traefik");
        }
        catch
        {
            return false;
        }
    }

    private void EnsureGlobalProxyNetwork(bool debug = false)
    {
        var existing = _execCommand.Exec($"docker network ls -q -f name=^{GlobalProxyNetworkName}$").Trim();
        if (string.IsNullOrEmpty(existing))
        {
            if (debug)
            {
                AnsiConsole.MarkupLine($"[blue]Creating Docker network '{GlobalProxyNetworkName}'...[/]");
            }
            _execCommand.Exec($"docker network create {GlobalProxyNetworkName}");
        }
    }

    public bool EnsureGlobalTraefikRunning(bool debug = false)
    {
        if (_environmentHelper.IsRunningInDevContainer())
        {
            return true;
        }

        EnsureGlobalProxyNetwork(debug);

        var traefikDir = GetGlobalTraefikDir();
        var dynamicDir = GetGlobalTraefikDynamicDir();
        var certsDir = GetGlobalTraefikCertsDir();

        Directory.CreateDirectory(traefikDir);
        Directory.CreateDirectory(dynamicDir);
        Directory.CreateDirectory(certsDir);

        var staticConfigPath = Path.Combine(traefikDir, "traefik.yml");
        if (!File.Exists(staticConfigPath))
        {
            var staticConfig = """
global:
  sendAnonymousUsage: false

api:
  dashboard: true
  insecure: true

providers:
  file:
    directory: /etc/traefik/dynamic
    watch: true

log:
  level: INFO
  format: common

entryPoints:
  http:
    address: ":80"
    http:
      redirections:
        entryPoint:
          to: https
          scheme: https
  https:
    address: ":443"
""";
            File.WriteAllText(staticConfigPath, staticConfig);
        }

        var runningId = _execCommand.Exec($"docker ps -q -f status=running -f name=^/{GlobalProxyContainerName}$").Trim();
        if (!string.IsNullOrEmpty(runningId))
        {
            return true;
        }

        var existingId = _execCommand.Exec($"docker ps -aq -f name=^/{GlobalProxyContainerName}$").Trim();
        if (!string.IsNullOrEmpty(existingId))
        {
            if (debug)
            {
                AnsiConsole.MarkupLine($"[blue]Starting existing global Traefik container '{GlobalProxyContainerName}'...[/]");
            }
            _execCommand.Exec($"docker start {GlobalProxyContainerName}");
            return true;
        }

        if (debug)
        {
            AnsiConsole.MarkupLine($"[blue]Starting global Traefik container '{GlobalProxyContainerName}'...[/]");
        }

        var runCmd = $"docker run -d --name {GlobalProxyContainerName} --restart unless-stopped " +
                     $"--network {GlobalProxyNetworkName} " +
                     $"-p 80:80 -p 443:443 -p 8083:8080 " +
                     $"-v /var/run/docker.sock:/var/run/docker.sock:ro " +
                     $"-v \"{staticConfigPath}:/etc/traefik/traefik.yml:ro\" " +
                     $"-v \"{dynamicDir}:/etc/traefik/dynamic:ro\" " +
                     $"-v \"{certsDir}:/etc/certs:ro\" " +
                     $"traefik:latest";

        _execCommand.Exec(runCmd);
        return true;
    }

    public bool StopGlobalTraefik(bool debug = false)
    {
        if (_environmentHelper.IsRunningInDevContainer())
        {
            return true;
        }

        var runningId = _execCommand.Exec($"docker ps -q -f status=running -f name=^/{GlobalProxyContainerName}$").Trim();
        if (string.IsNullOrEmpty(runningId))
        {
            return true;
        }

        AnsiConsole.MarkupLine($"[yellow]Stopping global Traefik container '{GlobalProxyContainerName}' because this project uses its own Traefik container...[/]");
        var (exitCode, output) = _execCommand.ExecWithExitCode($"docker stop {GlobalProxyContainerName}");
        if (exitCode != 0)
        {
            AnsiConsole.MarkupLine($"[red]Failed to stop global Traefik container '{GlobalProxyContainerName}': {Markup.Escape(output)}[/]");
            return false;
        }

        if (debug)
        {
            AnsiConsole.MarkupLine($"[green]Stopped global Traefik container '{GlobalProxyContainerName}'.[/]");
        }

        return true;
    }

    public bool StopGlobalTraefikIfUnused(string excludingProjectName = null, bool debug = false)
    {
        if (_environmentHelper.IsRunningInDevContainer())
        {
            return true;
        }

        var runningId = _execCommand.Exec($"docker ps -q -f status=running -f name=^/{GlobalProxyContainerName}$").Trim();
        if (string.IsNullOrEmpty(runningId))
        {
            return true;
        }

        var connectedOutput = _execCommand.Exec(
            $"docker ps -f status=running -f network={GlobalProxyNetworkName} --format '{{{{.Names}}}}|{{{{.Label \"com.docker.compose.project\"}}}}'");

        foreach (var line in connectedOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split('|', 2);
            var containerName = parts[0].Trim();
            var composeProject = parts.Length > 1 ? parts[1].Trim() : string.Empty;

            if (string.IsNullOrEmpty(containerName) ||
                string.Equals(containerName, GlobalProxyContainerName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(excludingProjectName) &&
                string.Equals(composeProject, excludingProjectName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (debug)
            {
                AnsiConsole.MarkupLine($"[grey]Keeping global Traefik container '{GlobalProxyContainerName}' running because container '{Markup.Escape(containerName)}' is still using it.[/]");
            }

            return true;
        }

        AnsiConsole.MarkupLine($"[yellow]Stopping global Traefik container '{GlobalProxyContainerName}' because no other running projects require it...[/]");
        var (exitCode, output) = _execCommand.ExecWithExitCode($"docker stop {GlobalProxyContainerName}");
        if (exitCode != 0)
        {
            AnsiConsole.MarkupLine($"[red]Failed to stop global Traefik container '{GlobalProxyContainerName}': {Markup.Escape(output)}[/]");
            return false;
        }

        if (debug)
        {
            AnsiConsole.MarkupLine($"[green]Stopped global Traefik container '{GlobalProxyContainerName}'.[/]");
        }

        return true;
    }

    public void RemoveProjectTraefikConfig(string projectName, bool debug = false)
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return;
        }

        var configFile = Path.Combine(GetGlobalTraefikDynamicDir(), $"{projectName}.yml");
        if (File.Exists(configFile))
        {
            File.Delete(configFile);
            if (debug)
            {
                AnsiConsole.MarkupLine($"[yellow]Removed global Traefik config for project '{Markup.Escape(projectName)}'[/]");
            }
        }
    }

    public bool CreateTraefikConfig(bool debug = false)
    {
        var usesGlobal = UsesGlobalTraefik();
        var projectName = usesGlobal ? _dockerHelper.GetProjectName() : null;

        if (usesGlobal)
        {
            EnsureGlobalTraefikRunning(debug);
        }

        // Create the certificates and the devcontainer route config
        var certConfig = CreateTraefikCertificates(usesGlobal, debug);
        var routerConfig = CreateContainerRouteConfig(projectName, debug);

        // Serialize the traefik config
        var serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        var traefikDynamicConfig = new Dictionary<string, object> { { "tls", certConfig }, { "http", routerConfig } };
        var outputYaml = serializer.Serialize(traefikDynamicConfig);

        string outputPath;
        if (usesGlobal)
        {
            Directory.CreateDirectory(GetGlobalTraefikDynamicDir());
            outputPath = Path.Combine(GetGlobalTraefikDynamicDir(), $"{projectName}.yml");
        }
        else
        {
            var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
            outputPath = Path.Combine(workspacePath, ".devcontainer", "traefik", "config", "dynamic.yml");
            var outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }
        }

        File.WriteAllText(outputPath, outputYaml);

        return true;
    }

    private Dictionary<string, object> CreateContainerRouteConfig(string projectName = null, bool debug = false)
    {
        var services = _servicesConfig.Services;
        var routerConfig = new Dictionary<string, object> { { "routers", new Dictionary<string, dynamic>() }, { "services", new Dictionary<string, dynamic>() } };

        foreach (KeyValuePair<string, ServiceEntryConfiguration> service in services)
        {
            if (!service.Value.Active)
            {
                if (debug)
                {
                    AnsiConsole.MarkupLine($"[yellow]Service {service.Value.Name} is not active[/]");
                }

                continue;
            }

            if (!string.IsNullOrEmpty(projectName) && string.Equals(service.Key, "traefik", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CreateServiceRouteConfig(ref routerConfig, service, false, projectName, debug);
        }

        // Add the devcontainer route config
        var devcontainerService = new ServiceEntryConfiguration
        {
            Name = "devcontainer",
            Description = "Devcontainer for the development environment",
            Category = "devcontainer",
            Active = true,
            Port = 8080,
            SubDomain = _generalConfig.Proxy.SubDomain
        };

        CreateServiceRouteConfig(ref routerConfig, new KeyValuePair<string, ServiceEntryConfiguration>("devcontainer", devcontainerService), true, projectName, debug);
        
        return routerConfig;
    }

    private bool CreateServiceRouteConfig(ref Dictionary<string, dynamic> routerConfig, KeyValuePair<string, ServiceEntryConfiguration> service, bool isDevContainer = false, string projectName = null, bool debug = false)
    {
        var domain = _generalConfig.Proxy.Domain;
        var globalSubDomain = _generalConfig.Proxy.SubDomain;
        var serviceName = service.Key;
        var subDomain = service.Value.SubDomain;
        var port = service.Value.Port;
        var isGlobal = !string.IsNullOrEmpty(projectName);
        var routeKey = isGlobal ? $"{projectName}-{serviceName}" : serviceName;
        var targetHost = isGlobal ? $"{projectName}-{serviceName}" : serviceName;
        
        if (subDomain == "" || port == 0)
        {
            if (debug)
            {
                AnsiConsole.MarkupLine($"[red]No subdomain or port defined for {serviceName}[/]");
            }

            return true;
        }
        
        if (debug)
        {
            AnsiConsole.MarkupLine($"[green]Adding traefik config for {routeKey}[/]");
        }

        string rule;
        
        if (!isDevContainer)
        {
            rule = isGlobal
                ? $"Host(`{subDomain}.{globalSubDomain}.{domain}`)"
                : $"Host(`{subDomain}.{globalSubDomain}.{domain}`) || Host(`{subDomain}.{domain}`)";
        }
        else
        {
            // Add the global subdomain and the www subdomain
            rule = isGlobal
                ? $"Host(`{globalSubDomain}.{domain}`) || Host(`www.{globalSubDomain}.{domain}`)"
                : $"Host(`{globalSubDomain}.{domain}`) || Host(`www.{globalSubDomain}.{domain}`) || Host(`devcontainer.dev.localhost`) || Host(`www.devcontainer.dev.localhost`)";

            // Add the workspaces subdomains
            if (_workspacesConfig.Workspaces.Count > 0)
            {
                foreach (KeyValuePair<string, WorkspaceEntryConfiguration> workspace in _workspacesConfig.Workspaces)
                {
                    if (workspace.Value.SubDomains.Count == 0) continue;
                    
                    foreach (string wsubDomain in workspace.Value.SubDomains)
                    {
                        rule += $" || Host(`{wsubDomain}.{globalSubDomain}.{domain}`)";
                    }
                }
            }
        }
        
        routerConfig["routers"][routeKey] = new Dictionary<string, dynamic>
        {
            { "rule", rule },
            { "entrypoints", "https" },
            { "tls", true },
            { "service", routeKey }
        };

        routerConfig["services"][routeKey] = new Dictionary<string, object>
        {
            { "loadBalancer", new Dictionary<string, object> { { "servers", new List<object> { new Dictionary<string, object> { { "url", $"http://{targetHost}:{port}" } } } } } },
        };

        return true;
    }

    private string GetRootCaDir() => Path.Combine(_pathHelper.GetRootDirectory(), "certs");

    private string GetCertificateDir()
    {
        if (UsesGlobalTraefik())
        {
            return GetGlobalTraefikCertsDir();
        }

        var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());
        return Path.Combine(workspacePath, ".devcontainer", "traefik", "certs");
    }

    public string GetRootCaCertPath() => Path.Combine(GetRootCaDir(), "rootCA.pem");

    public bool RootCaExists()
    {
        var rootCaDir = GetRootCaDir();
        return File.Exists(Path.Combine(rootCaDir, "rootCA.pem")) ||
               File.Exists(Path.Combine(rootCaDir, "rootCA-key.pem"));
    }

    public bool InstallRootCa(bool debug = false)
    {
        var rootCaCertPath = GetRootCaCertPath();

        if (!File.Exists(rootCaCertPath))
        {
            AnsiConsole.MarkupLine($"[red]Root CA certificate not found at {Markup.Escape(rootCaCertPath)}. Run 'webdev tools update-certs' first.[/]");
            return false;
        }

        if (_environmentHelper.IsRunningInDevContainer())
        {
            AnsiConsole.MarkupLine("[yellow]Cannot install the root CA certificate from inside a devcontainer. Run this command on your host machine instead.[/]");
            PrintManualCertInstallInstructions(rootCaCertPath);
            return false;
        }

        if (IsWslWithWindowsInterop())
        {
            var windowsInstalled = InstallRootCaInWindowsStore(rootCaCertPath, debug, out var windowsPath);
            var wslInstalled = InstallRootCaInLinuxTrustStore(rootCaCertPath, debug);

            if (!windowsInstalled || !wslInstalled)
            {
                PrintManualCertInstallInstructions(rootCaCertPath, windowsPath);
                return false;
            }

            return true;
        }

        if (OperatingSystem.IsLinux())
        {
            if (InstallRootCaInLinuxTrustStore(rootCaCertPath, debug))
            {
                return true;
            }

            PrintManualCertInstallInstructions(rootCaCertPath);
            return false;
        }

        if (OperatingSystem.IsMacOS())
        {
            if (InstallRootCaInMacOsKeychain(rootCaCertPath, debug))
            {
                return true;
            }

            PrintManualCertInstallInstructions(rootCaCertPath);
            return false;
        }

        AnsiConsole.MarkupLine("[yellow]Automatic certificate installation is only supported on Linux, WSL, and macOS.[/]");
        PrintManualCertInstallInstructions(rootCaCertPath);
        return false;
    }

    private bool InstallRootCaInWindowsStore(string rootCaCertPath, bool debug, out string windowsPath)
    {
        var (wslPathExitCode, wslPathOutput) = _execCommand.ExecWithExitCode($"wslpath -w \"{rootCaCertPath}\"");
        windowsPath = wslPathExitCode == 0 ? wslPathOutput.Trim() : string.Empty;

        if (string.IsNullOrEmpty(windowsPath))
        {
            AnsiConsole.MarkupLine("[red]Failed to convert the root CA path to a Windows path.[/]");
            return false;
        }

        AnsiConsole.MarkupLine("[blue]Installing root CA certificate into the Windows CurrentUser Root store...[/]");
        AnsiConsole.MarkupLine("[grey]If Windows shows a security warning dialog, click Yes to trust the certificate.[/]");

        var escapedWindowsPath = windowsPath.Replace("'", "'\\''");
        string installCmd;
        if (!string.IsNullOrWhiteSpace(_execCommand.Exec("command -v certutil.exe")))
        {
            installCmd = $"certutil.exe -addstore -user Root '{escapedWindowsPath}'";
        }
        else
        {
            installCmd = $"powershell.exe -NoProfile -Command 'Import-Certificate -FilePath \"{escapedWindowsPath}\" -CertStoreLocation Cert:\\CurrentUser\\Root'";
        }

        var output = _execCommand.Exec($"{installCmd}; echo \"EXIT_CODE:$?\"");
        var exitCodeLine = output.Split('\n').LastOrDefault(l => l.StartsWith("EXIT_CODE:"));

        if (debug)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(output)}[/]");
        }

        if (exitCodeLine == "EXIT_CODE:0")
        {
            AnsiConsole.MarkupLine("[green]Root CA certificate successfully installed in the Windows CurrentUser Root certificate store.[/]");
            AnsiConsole.MarkupLine("[grey]Note for Firefox: if Firefox does not trust the certificate automatically, enable 'security.enterprise_roots.enabled' in about:config or import the certificate manually in Firefox Settings.[/]");
            return true;
        }

        AnsiConsole.MarkupLine("[red]Failed to install the root CA certificate into the Windows certificate store.[/]");
        return false;
    }

    private bool InstallRootCaInLinuxTrustStore(string rootCaCertPath, bool debug)
    {
        var sudoPrefix = _execCommand.Exec("id -u").Trim() == "0" ? "" : "sudo ";
        string installCmd;

        if (!string.IsNullOrWhiteSpace(_execCommand.Exec("command -v update-ca-certificates")))
        {
            installCmd = $"{sudoPrefix}cp \"{rootCaCertPath}\" /usr/local/share/ca-certificates/webdev-rootCA.crt && {sudoPrefix}update-ca-certificates";
        }
        else if (!string.IsNullOrWhiteSpace(_execCommand.Exec("command -v update-ca-trust")))
        {
            installCmd = $"{sudoPrefix}cp \"{rootCaCertPath}\" /etc/pki/ca-trust/source/anchors/webdev-rootCA.pem && {sudoPrefix}update-ca-trust extract";
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]Could not find 'update-ca-certificates' or 'update-ca-trust' to install the root CA in the Linux trust store.[/]");
            return false;
        }

        AnsiConsole.MarkupLine("[blue]Installing root CA certificate into the Linux/WSL system trust store...[/]");

        var output = _execCommand.Exec($"{installCmd}; echo \"EXIT_CODE:$?\"");
        var exitCodeLine = output.Split('\n').LastOrDefault(l => l.StartsWith("EXIT_CODE:"));

        if (debug)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(output)}[/]");
        }

        if (exitCodeLine == "EXIT_CODE:0")
        {
            AnsiConsole.MarkupLine("[green]Root CA certificate successfully installed in the Linux/WSL system trust store.[/]");
            return true;
        }

        AnsiConsole.MarkupLine("[red]Failed to install the root CA certificate into the Linux/WSL system trust store.[/]");
        return false;
    }

    private bool InstallRootCaInMacOsKeychain(string rootCaCertPath, bool debug)
    {
        var sudoPrefix = _execCommand.Exec("id -u").Trim() == "0" ? "" : "sudo ";
        var installCmd = $"{sudoPrefix}security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain \"{rootCaCertPath}\"";

        AnsiConsole.MarkupLine("[blue]Installing root CA certificate into the macOS System Keychain...[/]");

        var output = _execCommand.Exec($"{installCmd}; echo \"EXIT_CODE:$?\"");
        var exitCodeLine = output.Split('\n').LastOrDefault(l => l.StartsWith("EXIT_CODE:"));

        if (debug)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(output)}[/]");
        }

        if (exitCodeLine == "EXIT_CODE:0")
        {
            AnsiConsole.MarkupLine("[green]Root CA certificate successfully installed in the macOS System Keychain.[/]");
            AnsiConsole.MarkupLine("[grey]Note for Firefox: if Firefox does not trust the certificate automatically, enable 'security.enterprise_roots.enabled' in about:config or import the certificate manually in Firefox Settings.[/]");
            return true;
        }

        AnsiConsole.MarkupLine("[red]Failed to install the root CA certificate into the macOS System Keychain.[/]");
        return false;
    }

    private bool IsWslWithWindowsInterop()
    {
        var isWsl = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME"));
        if (!isWsl && File.Exists("/proc/version"))
        {
            isWsl = File.ReadAllText("/proc/version").Contains("microsoft", StringComparison.OrdinalIgnoreCase);
        }

        if (!isWsl)
        {
            return false;
        }

        var hasWslPath = !string.IsNullOrWhiteSpace(_execCommand.Exec("command -v wslpath"));
        var hasCertUtil = !string.IsNullOrWhiteSpace(_execCommand.Exec("command -v certutil.exe"));
        var hasPowerShell = !string.IsNullOrWhiteSpace(_execCommand.Exec("command -v powershell.exe"));

        return hasWslPath && (hasCertUtil || hasPowerShell);
    }

    private static void PrintManualCertInstallInstructions(string linuxCertPath, string windowsCertPath = null)
    {
        var displayWinPath = windowsCertPath ?? "<path-to-rootCA.pem>";

        AnsiConsole.MarkupLine("");
        AnsiConsole.MarkupLine($"[bold]Root CA certificate location:[/] {Markup.Escape(linuxCertPath)}");
        AnsiConsole.MarkupLine("");
        AnsiConsole.MarkupLine("[bold]Manual installation instructions:[/]");
        AnsiConsole.MarkupLine($"  [blue]Windows (PowerShell):[/] Import-Certificate -FilePath \"{Markup.Escape(displayWinPath)}\" -CertStoreLocation Cert:\\CurrentUser\\Root");
        AnsiConsole.MarkupLine($"  [blue]Windows (CMD):[/]        certutil -addstore -user Root \"{Markup.Escape(displayWinPath)}\"");
        AnsiConsole.MarkupLine($"  [blue]Linux (Debian/Ubuntu):[/] sudo cp \"{Markup.Escape(linuxCertPath)}\" /usr/local/share/ca-certificates/webdev-rootCA.crt && sudo update-ca-certificates");
        AnsiConsole.MarkupLine($"  [blue]macOS:[/]                sudo security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain \"{Markup.Escape(linuxCertPath)}\"");
    }

    public bool RecreateCertificates(bool recreateRootCa = false, bool debug = false)
    {
        if (string.IsNullOrEmpty(_generalConfig.Proxy.Domain) || string.IsNullOrEmpty(_generalConfig.Proxy.SubDomain))
        {
            AnsiConsole.MarkupLine("[red]No domain or subdomain defined in the config[/]");
            return false;
        }

        var rootCaDir = GetRootCaDir();
        var certificateDir = GetCertificateDir();

        if (!Directory.Exists(rootCaDir))
        {
            Directory.CreateDirectory(rootCaDir);
        }

        if (!Directory.Exists(certificateDir))
        {
            Directory.CreateDirectory(certificateDir);
        }

        if (recreateRootCa)
        {
            var rootCaCert = Path.Combine(rootCaDir, "rootCA.pem");
            var rootCaKey = Path.Combine(rootCaDir, "rootCA-key.pem");

            if (File.Exists(rootCaCert))
            {
                File.Delete(rootCaCert);
            }

            if (File.Exists(rootCaKey))
            {
                File.Delete(rootCaKey);
            }
        }

        var domain = $"{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}";
        var certFile = Path.Combine(certificateDir, $"_wildcard.{domain}.pem");
        var keyFile = Path.Combine(certificateDir, $"_wildcard.{domain}-key.pem");

        if (File.Exists(certFile))
        {
            File.Delete(certFile);
        }

        if (File.Exists(keyFile))
        {
            File.Delete(keyFile);
        }

        GenerateCertificates(rootCaDir, certificateDir, debug);

        return File.Exists(certFile) && File.Exists(keyFile);
    }

    private void GenerateCertificates(string rootCaDir, string certificateDir, bool debug = false)
    {
        var baseDomain = _generalConfig.Proxy.Domain;
        var fullDomain = $"{_generalConfig.Proxy.SubDomain}.{baseDomain}";
        var certFileName = $"_wildcard.{fullDomain}.pem";
        var keyFileName = $"_wildcard.{fullDomain}-key.pem";

        var sanDomains = new List<string>
        {
            $"*.{fullDomain}",
            fullDomain,
            $"*.{baseDomain}",
            "devcontainer.dev.localhost",
            "www.devcontainer.dev.localhost"
        }.Distinct(StringComparer.OrdinalIgnoreCase);

        var sanArgs = string.Join(" ", sanDomains.Select(d => $@"""{d}"""));

        // Run mkcert in a container to generate certs
        var dockerCmd = $@"
            docker run --rm --user 1000:1000 -e CAROOT=/tmp/mkcert -v {rootCaDir}:/tmp/mkcert -v {certificateDir}:/certs -w /certs alpine/mkcert -cert-file ""{certFileName}"" -key-file ""{keyFileName}"" {sanArgs}
        ";

        _execCommand.Exec(dockerCmd);

        if (debug)
        {
            AnsiConsole.MarkupLine($"[green]Certificates created[/]");
        }
    }

    private Dictionary<string, object> CreateTraefikCertificates(bool usesGlobal, bool debug = false)
    {
        var certificateDir = GetCertificateDir();
        var rootCaDir = GetRootCaDir();

        if (!Directory.Exists(rootCaDir))
        {
            Directory.CreateDirectory(rootCaDir);
        }
        
        // Make sure the proxy settings exist in the config
        if (_generalConfig.Proxy.Domain == "" || _generalConfig.Proxy.SubDomain == "")
        {
            if (debug)
            {
                AnsiConsole.MarkupLine($"[red]No domain or subdomain defined in the config[/]");
            }

            return new Dictionary<string, object>();
        }
        
        if (!Directory.Exists(certificateDir))
        {
            Directory.CreateDirectory(certificateDir);
        }
        
        // Check if the certificates already exist
        if (!File.Exists(Path.Combine(certificateDir, $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}.pem")) ||
            !File.Exists(Path.Combine(certificateDir, $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}-key.pem")))
        {
            GenerateCertificates(rootCaDir, certificateDir, debug);
        }
        else
        {
            if (debug)
            {
                AnsiConsole.MarkupLine($"[yellow]Certificates already exist[/]");
            }
        }      

        var traefikConfig = new Dictionary<string, object>();

        // Only set default store for legacy per-project Traefik; in global Traefik SNI picks the matching cert per project
        if (!usesGlobal)
        {
            traefikConfig["stores"] = new Dictionary<string, object>
            {
                { "default", new Dictionary<string, object> { { "defaultCertificate", new Dictionary<string, string> { { "certFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}.pem") }, { "keyFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}-key.pem") } } } } }
            };
        }
        
        traefikConfig["certificates"] = new List<Dictionary<string, string>>
        {
            new Dictionary<string, string>
            {
                { "certFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}.pem") },
                { "keyFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}-key.pem") }
            }
        };      

        if (debug)
        {
            AnsiConsole.MarkupLine($"[green]Traefik config for certificates updated[/]");
        }

        return traefikConfig;
    }
}
