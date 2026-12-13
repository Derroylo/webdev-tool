using System;
using System.IO;
using WebDev.Tool.Classes.Configuration;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WebDev.Tool.Helper.Internal.Config
{
    internal class ConfigReader
    {
        private static readonly IDeserializer Deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        public static Configuration ReadConfigFile(string configFile)
        {
            return Deserializer.Deserialize<Configuration>(File.ReadAllText(configFile));
        }

        /// <summary>
        /// Attempts to parse a config file without mutating the loaded application configuration.
        /// Returns false when the file cannot be deserialized.
        /// </summary>
        public static bool TryValidateConfigFile(string configFile, out Exception error)
        {
            error = null;

            try
            {
                var config = ReadConfigFile(configFile);

                return config != null;
            }
            catch (Exception ex)
            {
                error = ex;

                return false;
            }
        }
    }
}