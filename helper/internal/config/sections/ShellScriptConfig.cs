using System.Collections.Generic;

namespace WebDev.Tool.Helper.Internal.Config.Sections
{
    public class ShellScriptConfig(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, ConfigState _state): ConfigHelper(_pathHelper, _environmentHelper, _state)
    {
        public List<string> AdditionalDirectories => appConfig.ShellScripts.AdditionalDirectories;
    }
}