using System.Collections.Generic;
using WebDev.Tool.Classes.Configuration;

namespace WebDev.Tool.Helper.Internal.Config.Sections;

public class TasksConfig(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, ConfigState _state): ConfigHelper(_pathHelper, _environmentHelper, _state)
{
    public Dictionary<string, TaskEntryConfiguration> Tasks
    {
        get => appConfig.Tasks;

        set {
            ConfigUpdated = true;

            appConfig.Tasks = value;
        }
    }
}