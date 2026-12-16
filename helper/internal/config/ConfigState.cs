using WebDev.Tool.Classes.Configuration;

namespace WebDev.Tool.Helper.Internal.Config
{
    public class ConfigState
    {
        public Configuration AppConfig { get; set; }

        public bool ConfigFileExists { get; set; }

        public bool ConfigUpdated { get; set; }

        public bool ConfigFileValid { get; set; }
    }
}
