using System.ComponentModel;

namespace WebDev.Tool.Classes.Configuration
{
    public class ConfigConfiguration
    {       
        public ProxyConfiguration Proxy { get; set; } = new();
        
        [DefaultValue("workspaces")]
        public string WorkspaceFolder { get; set; } = "workspaces";

        [DefaultValue("docker-compose.yml")]
        public string ComposeFileName { get; set; } = "docker-compose.yml";
    }
}