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

public class TraefikHelper(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, GeneralConfig _generalConfig, WorkspacesConfig _workspacesConfig, ServicesConfig _servicesConfig, ExecCommand _execCommand) : ITraefikHelper
{
    public bool CreateTraefikConfig(bool debug = false)
    {
        var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());

        // Create the certificates and the devcontainer route config
        var certConfig = CreateTraefikCertificates(debug);
        var routerConfig = CreateContainerRouteConfig(debug);

        // Serialize the traefik config
        var serializer = new SerializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();
        var traefikDynamicConfig = new Dictionary<string, object> { { "tls", certConfig }, { "http", routerConfig } };
        var outputYaml = serializer.Serialize(traefikDynamicConfig);
        
        File.WriteAllText(Path.Combine(workspacePath, ".devcontainer", "traefik", "config", "dynamic.yml"), outputYaml);

        return true;
    }

    private Dictionary<string, object> CreateContainerRouteConfig(bool debug = false)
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

            CreateServiceRouteConfig(ref routerConfig, service, false, debug);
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

        CreateServiceRouteConfig(ref routerConfig, new KeyValuePair<string, ServiceEntryConfiguration>("devcontainer", devcontainerService), true, debug);
        
        return routerConfig;
    }

    private bool CreateServiceRouteConfig(ref Dictionary<string, dynamic> routerConfig, KeyValuePair<string, ServiceEntryConfiguration> service, bool isDevContainer = false, bool debug = false)
    {
        var domain = _generalConfig.Proxy.Domain;
        var globalSubDomain = _generalConfig.Proxy.SubDomain;
        var serviceName = service.Key;
        var subDomain = service.Value.SubDomain;
        var port = service.Value.Port;
        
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
            AnsiConsole.MarkupLine($"[green]Adding traefik config for {serviceName}[/]");
        }

        string rule;
        
        if (!isDevContainer)
        {
            rule = $"Host(`{subDomain}.{globalSubDomain}.{domain}`) || Host(`{subDomain}.{domain}`)";
        }
        else
        {
            // Add the global subdomain and the www subdomain
            rule = $"Host(`{globalSubDomain}.{domain}`) || Host(`www.{globalSubDomain}.{domain}`) || Host(`devcontainer.dev.localhost`) || Host(`www.devcontainer.dev.localhost`)";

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
        
        routerConfig["routers"][serviceName] = new Dictionary<string, dynamic>
        {
            { "rule", rule },
            { "entrypoints", "https" },
            { "tls", true },
            { "service", $"{serviceName}" }
        };

        routerConfig["services"][serviceName] = new Dictionary<string, object>
        {
            { "loadBalancer", new Dictionary<string, object> { { "servers", new List<object> { new Dictionary<string, object> { { "url", $"http://{serviceName}:{port}" } } } } } },
        };

        return true;
    }

    private string GetRootCaDir() => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "certs");

    private string GetCertificateDir()
    {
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
        windowsPath = _execCommand.Exec($"wslpath -w \"{rootCaCertPath}\"").Trim();

        if (string.IsNullOrEmpty(windowsPath))
        {
            AnsiConsole.MarkupLine("[red]Failed to convert the root CA path to a Windows path.[/]");
            return false;
        }

        AnsiConsole.MarkupLine("[blue]Installing root CA certificate into the Windows CurrentUser Root store...[/]");
        AnsiConsole.MarkupLine("[grey]If Windows shows a security warning dialog, click Yes to trust the certificate.[/]");

        string installCmd;
        if (!string.IsNullOrWhiteSpace(_execCommand.Exec("command -v certutil.exe")))
        {
            installCmd = $"certutil.exe -addstore -user Root \"{windowsPath}\"";
        }
        else
        {
            installCmd = $"powershell.exe -NoProfile -Command \"Import-Certificate -FilePath '{windowsPath}' -CertStoreLocation Cert:\\CurrentUser\\Root\"";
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

    private Dictionary<string, object> CreateTraefikCertificates(bool debug = false)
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

        // Update the traefik configuration to use the new certificates
        traefikConfig["stores"] = new Dictionary<string, object>
        {
            { "default", new Dictionary<string, object> { { "defaultCertificate", new Dictionary<string, string> { { "certFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}.pem") }, { "keyFile", Path.Combine("/etc/certs/", $"_wildcard.{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}-key.pem") } } } } }
        };
        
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
