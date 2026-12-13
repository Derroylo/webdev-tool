using System.Collections.Generic;

namespace WebDev.Tool.Helper.Docker;

public interface IDockerHelper
{
    List<string> GetRunningContainers(string name);
    List<string> GetRunningDevContainers();
    void StopContainer(string name);
    string GetProjectName();
    bool ValidateComposeProjectConfig();
    string GetRunningServiceContainerId(string serviceName);
}
