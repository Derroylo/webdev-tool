using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WebDev.Tool.Helper.Php
{
    public partial class PhpVersionHelper(IExecCommand _execCommand) : IPhpVersionHelper
    {
        [GeneratedRegex(@"Alternative: /usr/bin/php(\d+\.\d+)")]
        private static partial Regex AlternativeVersionRegex();

        /// <summary>
        /// Returns the installed PHP versions (e.g. "8.3", "8.2") sorted descending, so index 0 is always the newest version.
        /// </summary>
        public List<string> GetAvailablePhpVersions()
        {
            string output = _execCommand.Exec("update-alternatives --query php");

            return AlternativeVersionRegex().Matches(output)
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .OrderByDescending(v => Version.Parse(v))
                .ToList();
        }

        public string GetCurrentPhpVersion()
        {
            string output = GetCurrentPhpVersionOutput();

            Match match = PhpVersionMatchRegex().Match(output);

            if (!match.Success) {
                throw new Exception("Failed to parse the php version command output to find the active version.");
            }

            return match.Groups[1].Value;
        }

        // Matches the version in the output of "php -version", e.g. "PHP 8.2.3 (cli) ..." -> "8.2"
        [GeneratedRegex(@"PHP (\d+\.\d+)")]
        private partial Regex PhpVersionMatchRegex();

        public string GetCurrentPhpVersionOutput()
        {
            return _execCommand.Exec("php -version");
        }
    }
}
