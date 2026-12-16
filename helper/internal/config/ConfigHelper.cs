using System;
using System.IO;
using Spectre.Console;
using WebDev.Tool.Classes.Configuration;
using WebDev.Tool.Helper.Internal.Config.Sections;

namespace WebDev.Tool.Helper.Internal.Config
{
    public class ConfigHelper(IPathHelper _pathHelper, IEnvironmentHelper _environmentHelper, ConfigState _state) : IConfigHelper
    {
        protected Configuration appConfig
        {
            get => _state.AppConfig;
            set => _state.AppConfig = value;
        }

        public bool ConfigFileExists => _state.ConfigFileExists;

        public bool ConfigUpdated
        {
            get => _state.ConfigUpdated;
            set => _state.ConfigUpdated = value;
        }

        public bool IsConfigFileValid => _state.ConfigFileValid;

        public bool IsConfigFileLoaded => appConfig != null && _state.ConfigFileValid && _state.ConfigFileExists;

        public void ReadConfigFile(bool rethrowParseException = false)
        {
            // Reset everything
            _state.ConfigFileExists = false;
            _state.ConfigFileValid = false;
            appConfig = null;

            var configFileWithPath = GetConfigFileWithPath();

            if (!File.Exists(configFileWithPath)) {
                _state.ConfigFileExists = false;
                _state.ConfigFileValid = false;

                // Init the app config with default data if there is no config file present
                appConfig = new Configuration();

                // Add the default workspace
                appConfig.Workspaces.Add("main", new WorkspaceEntryConfiguration {
                    Name = "Main Workspace",
                    Description = "This is the default workspace."
                });
                
                return;
            }

            _state.ConfigFileExists = true;

            try {
                appConfig = ConfigReader.ReadConfigFile(configFileWithPath);
            } catch {
                _state.ConfigFileValid = false;

                if (rethrowParseException) {
                    // Init the app config with default data if the existing config file is invalid
                    appConfig = new Configuration();

                    // Add the default workspace
                    appConfig.Workspaces.Add("main", new WorkspaceEntryConfiguration {
                        Name = "Main Workspace",
                        Description = "This is the default workspace."
                    });
                    
                    throw;
                }
            }

            if (appConfig == null) {
                _state.ConfigFileValid = false;

                // Init the app config with default data if the existing config file is invalid
                appConfig = new Configuration();
                
                // Add the default workspace
                appConfig.Workspaces.Add("main", new WorkspaceEntryConfiguration {
                    Name = "Main Workspace",
                    Description = "This is the default workspace."
                });

                return;
            }
            
            _state.ConfigFileValid = true;
            
            // Make sure the default workspace is always present
            if (!appConfig.Workspaces.ContainsKey("main")) {
                appConfig.Workspaces.Add("main", new WorkspaceEntryConfiguration {
                    Name = "Main Workspace",
                    Description = "This is the default workspace."
                });
            }
        }

        public void SaveConfigFile()
        {
            var configFileWithPath = GetConfigFileWithPath();

            try {
                ConfigWriter.WriteConfigFile(configFileWithPath, appConfig);
            } catch {
                throw;
            }
        }
        
        private string GetConfigFileWithPath()
        {
            return _pathHelper.GetWorkspacePath(_environmentHelper.IsRunningInDevContainer()) + "/.devcontainer/webdev.yml";
        }
    }
}
