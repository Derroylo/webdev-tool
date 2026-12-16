using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Spectre.Console;
using WebDev.Tool.Helper.Internal.Config.Sections;
using WebDev.Tool.Helper.Internal;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Docker
{
    public class DockerComposeHelper(GeneralConfig _generalConfig, IExecCommand _execCommand, IDebugOutputHelper _debugOutputHelper) : IDockerComposeHelper
    {
        public string GetFile()
        {
            var filename = _generalConfig.ComposeFileName;

            var workspacePath = Environment.GetEnvironmentVariable("WEBDEV_WORKSPACE_FOLDER");

            if (string.IsNullOrEmpty(workspacePath)) {
                workspacePath = Directory.GetCurrentDirectory();
            }

            return workspacePath + "/.devcontainer/" + filename;
        }
        
        private static readonly YamlDotNet.Serialization.IDeserializer ComposeDeserializer = new YamlDotNet.Serialization.DeserializerBuilder()
                                    .WithNamingConvention(CamelCaseNamingConvention.Instance)
                                    .Build();

        public Dictionary<string, Dictionary<string, string>> GetServices(string filename)
        {
            var services = new Dictionary<string, Dictionary<string, string>>();

            dynamic dockerCompose = ComposeDeserializer.Deserialize<dynamic>(File.ReadAllText(filename));

            foreach (KeyValuePair<object, object> item in dockerCompose["services"]) {
                var serviceInfos = new Dictionary<string, string>();

                string alias = item.Key.ToString();               
                string serviceName = item.Key.ToString();

                if (((Dictionary<object, object>) dockerCompose["services"][alias]).ContainsKey("container_name")) {
                    alias = dockerCompose["services"][alias]["container_name"].ToString();
                }

                serviceInfos.Add("alias", alias);

                try
                {
                    if (dockerCompose["services"][serviceName].ContainsKey("image")) {
                        serviceInfos.Add("image", dockerCompose["services"][serviceName]["image"].ToString());
                    }

                    if (((Dictionary<object, object>) dockerCompose["services"][serviceName]).ContainsKey("environment")) {
                        if (dockerCompose["services"][serviceName]["environment"].ContainsKey("VIRTUAL_HOST")) {
                            serviceInfos.Add("url", dockerCompose["services"][serviceName]["environment"]["VIRTUAL_HOST"].ToString());
                        }
                    }
                } catch (Exception ex)
                {
                    // Ignore if keys are not found
                    _debugOutputHelper.WriteErrorOutput("Error getting service information", ex);
                }
                
                services.Add(item.Key.ToString(), serviceInfos);
            }

            return services;
        }

        public bool IsServiceStarted(string name)
        {
            var result = _execCommand.Exec("docker ps -q -f status=running -f name=^/" + name);

            if (result.Trim().Length == 0) {
                return false;
            }

            return true;
        }

        public string ResolveComposePorts(string composeFile)
        {
            if (!File.Exists(composeFile))
            {
                return null;
            }

            var content = File.ReadAllText(composeFile);
            var matches = Regex.Matches(content, @"\$\{(WEBDEV_[A-Z0-9_]+_PORT):-(\d+)\}");
            if (matches.Count == 0)
            {
                return null;
            }

            var usedPorts = GetDockerPublishedPorts();
            var envLines = new List<string>();
            var seenVars = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match match in matches)
            {
                var varName = match.Groups[1].Value;
                if (!seenVars.Add(varName))
                {
                    continue;
                }

                if (!int.TryParse(match.Groups[2].Value, out var defaultPort))
                {
                    continue;
                }

                var assignedPort = FindFreePort(defaultPort, usedPorts);
                usedPorts.Add(assignedPort);
                envLines.Add($"{varName}={assignedPort}");

                if (assignedPort != defaultPort)
                {
                    AnsiConsole.MarkupLine($"[yellow]Port {defaultPort} is already in use -> using port [bold]{assignedPort}[/] for {Markup.Escape(varName)}[/]");
                }
            }

            if (envLines.Count == 0)
            {
                return null;
            }

            var composeDir = Path.GetDirectoryName(composeFile) ?? Directory.GetCurrentDirectory();
            var envFilePath = Path.Combine(composeDir, ".env.webdev");
            File.WriteAllLines(envFilePath, envLines);

            return envFilePath;
        }

        private HashSet<int> GetDockerPublishedPorts()
        {
            var ports = new HashSet<int>();
            try
            {
                var output = _execCommand.Exec("docker ps --format \"{{.Ports}}\"");
                foreach (Match match in Regex.Matches(output, @":(\d+)->"))
                {
                    if (int.TryParse(match.Groups[1].Value, out var port))
                    {
                        ports.Add(port);
                    }
                }
            }
            catch
            {
                // Ignore if docker ps fails; TcpListener check still applies
            }

            return ports;
        }

        private static int FindFreePort(int startPort, HashSet<int> usedPorts)
        {
            var port = startPort;
            while (port < 65535)
            {
                if (!usedPorts.Contains(port) && !IsHostPortInUse(port))
                {
                    return port;
                }

                port++;
            }

            return startPort;
        }

        private static bool IsHostPortInUse(int port)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                listener.Stop();
                return false;
            }
            catch (SocketException)
            {
                return true;
            }
        }
    }
}
