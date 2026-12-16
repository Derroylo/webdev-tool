using System.Collections.Generic;
using WebDev.Tool.Classes.Configuration;

namespace WebDev.Tool.Helper.Internal.Config.Sections;

public class WorkspacesConfig(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, ConfigState _state): ConfigHelper(_pathHelper, _environmentHelper, _state)
{
    public Dictionary<string, WorkspaceEntryConfiguration> Workspaces
    {
        get => appConfig.Workspaces;

        set {
            ConfigUpdated = true;

            appConfig.Workspaces = value;
        }
    }
}