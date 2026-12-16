using System.Collections.Generic;
using WebDev.Tool.Classes.Configuration;

namespace WebDev.Tool.Helper.Internal.Config.Sections;

public class SecretsConfig(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, ConfigState _state): ConfigHelper(_pathHelper, _environmentHelper, _state)
{
    public Dictionary<string, SecretConfiguration> Secrets
    {
        get => appConfig.Secrets;

        set
        {
            ConfigUpdated = true;
            
            appConfig.Secrets = value;
        }
    }
}