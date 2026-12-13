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

    private Dictionary<string, object> CreateTraefikCertificates(bool debug = false)
    {
        var workspacePath = _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer());

        var certificateDir = Path.Combine(workspacePath, ".devcontainer", "traefik", "certs");

        var rootCaDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "certs");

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
            var domain = $"{_generalConfig.Proxy.SubDomain}.{_generalConfig.Proxy.Domain}";
            var certFileName = $"_wildcard.{domain}.pem";
            var keyFileName = $"_wildcard.{domain}-key.pem";

            // Run mkcert in a container to generate certs (wildcard + apex domain)
            var dockerCmd = $@"
                docker run --rm --user 1000:1000 -e CAROOT=/tmp/mkcert -v {rootCaDir}:/tmp/mkcert -v {certificateDir}:/certs -w /certs alpine/mkcert -cert-file ""{certFileName}"" -key-file ""{keyFileName}"" ""*.{domain}"" ""{domain}""
            ";
            
            _execCommand.Exec(dockerCmd);

            if (debug)
            {
                AnsiConsole.MarkupLine($"[green]Certificates created[/]");
            }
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
