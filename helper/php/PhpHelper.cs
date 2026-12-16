using System;
using System.Collections.Generic;
using System.Linq;
using WebDev.Tool.Helper.Internal.Config.Sections;
using Spectre.Console;
using WebDev.Tool.Helper.Internal;

namespace WebDev.Tool.Helper.Php
{
    public class PhpHelper(
        IPhpVersionHelper _phpVersionHelper,
        IDebugOutputHelper _debugOutputHelper,
        PhpConfig _phpConfig,
        IExecCommand _execCommand
    ) : IPhpHelper
    {  
        public void SetNewPhpVersion(string newVersion)
        {
            AnsiConsole.Status()
                .AutoRefresh(true)
                .Start("Setting PHP Version to " + newVersion, ctx => 
                {
                    var availablePhpVersions = _phpVersionHelper.GetAvailablePhpVersions();

                    if (!availablePhpVersions.Contains(newVersion)) {
                        AnsiConsole.MarkupLine("Checking if the input is a valid php version....[red]Invalid[/]");

                        return;
                    }

                    AnsiConsole.MarkupLine("Checking if the input is a valid php version....[green1]Valid[/]");

                    string currentPhpVersion = _phpVersionHelper.GetCurrentPhpVersion();
                    string latestPhpVersion = availablePhpVersions[0];

                    // Apt and apache work is collected and executed at most once: one apt-get update, one install, one apache restart
                    bool aptUpdated = false;
                    bool apacheRestartNeeded = false;
                    HashSet<string> installedPackages = null;

                    void EnsureAptUpdated()
                    {
                        if (aptUpdated)
                        {
                            return;
                        }

                        var updateRes = _execCommand.Exec("sudo apt-get update");
                        aptUpdated = true;

                        AnsiConsole.MarkupLine("Updating package manager list...[green1]Done[/]");

                        _debugOutputHelper.WriteInfoOutput("Update result: " + updateRes, this);
                    }

                    HashSet<string> GetInstalledPackages()
                    {
                        installedPackages ??= ParsePackageNames(_execCommand.Exec("apt list --installed"));

                        return installedPackages;
                    }

                    void RestartApacheIfNeeded()
                    {
                        if (!apacheRestartNeeded)
                        {
                            return;
                        }

                        _execCommand.Exec("apachectl stop");
                        _execCommand.Exec("apachectl start");

                        AnsiConsole.MarkupLine("Restarting apache...[green1]Success[/]");

                        apacheRestartNeeded = false;
                    }

                    // Check if we have selected another version as the currently active one
                    if (newVersion != currentPhpVersion) {
                        // Update the CLI Version
                        _execCommand.Exec("sudo update-alternatives --set php /usr/bin/php" + newVersion);
                        AnsiConsole.MarkupLine("update-alternatives --set php /usr/bin/php" + newVersion + "...[green1]Success[/]");

                        _execCommand.Exec("sudo update-alternatives --set php-config /usr/bin/php-config" + newVersion);
                        AnsiConsole.MarkupLine("update-alternatives --set php-config /usr/bin/php-config" + newVersion + "...[green1]Success[/]");

                        _execCommand.Exec("sudo update-alternatives --set phpize /usr/bin/phpize" + newVersion);
                        AnsiConsole.MarkupLine("update-alternatives --set phpize /usr/bin/phpize" + newVersion + "...[green1]Success[/]");

                        // Update the version apache uses
                        EnsureAptUpdated();

                        _execCommand.Exec("sudo apt-get install -y libapache2-mod-php" + newVersion);
                        AnsiConsole.MarkupLine("apt-get install -y libapache2-mod-php" + newVersion + "...[green1]Success[/]");

                        _execCommand.Exec("sudo a2dismod php" + currentPhpVersion);
                        AnsiConsole.MarkupLine("a2dismod php" + currentPhpVersion + "...[green1]Success[/]");

                        _execCommand.Exec("sudo a2enmod php" + newVersion);
                        AnsiConsole.MarkupLine("a2enmod php" + newVersion + "...[green1]Success[/]");

                        // Apache is restarted once at the end instead of after every step
                        apacheRestartNeeded = true;

                        string testResult = _phpVersionHelper.GetCurrentPhpVersionOutput();

                        _debugOutputHelper.WriteInfoOutput("Test result: " + testResult, this);

                        if (!testResult.Contains(newVersion)) {
                            AnsiConsole.MarkupLine("Validating that the new version has been set....[red]Failed[/]");

                            RestartApacheIfNeeded();

                            return;
                        }

                        AnsiConsole.MarkupLine("Validating that the new version has been set...[green1]Success[/]");
                    }
                    else
                    {
                        AnsiConsole.MarkupLine("Selected PHP-Version is already active...[green1]Success[/]");
                    }

                    ctx.Status("Checking if the active php version has the same packages installed as the newest one...");

                    // Packages that have to be installed for the new version, installed together below
                    var packagesToInstall = new List<string>();

                    // Check if the newVersion is not the latest one and verify all packages are installed in the newVersion too
                    if (newVersion != latestPhpVersion) {
                        var installed = GetInstalledPackages();

                        var missingPackages = installed
                            .Where(p => p.Contains("php" + latestPhpVersion + "-"))
                            .Select(p => p.Replace("php" + latestPhpVersion + "-", "php" + newVersion + "-"))
                            .Where(p => !installed.Contains(p))
                            .ToList();

                        if (missingPackages.Count > 0) {
                            AnsiConsole.MarkupLine("Installing missing packages..." + string.Join(" ", missingPackages));

                            packagesToInstall.AddRange(missingPackages);
                        }
                    }

                    ctx.Status("Checking if additional packages are defined in the config file...");

                    if (_phpConfig.Packages.Count > 0) {
                        var installed = GetInstalledPackages();

                        var configPackages = _phpConfig.Packages
                            .Select(p => p.Replace("VERSION", newVersion).Replace("php-", "php" + newVersion + "-"))
                            .Where(p => !installed.Contains(p))
                            .ToList();

                        packagesToInstall.AddRange(configPackages);
                    } else {
                        AnsiConsole.MarkupLine("Checking if additional packages are defined in the config file...[cyan3]Not found[/]");
                    }

                    var uniquePackages = packagesToInstall.Distinct().ToList();

                    if (uniquePackages.Count > 0) {
                        EnsureAptUpdated();

                        var installRes = _execCommand.Exec("sudo apt-get install -y " + string.Join(" ", uniquePackages));
                        AnsiConsole.MarkupLine("Installing packages...[green1]Done[/]");

                        _debugOutputHelper.WriteInfoOutput("Install result: " + installRes, this);

                        // Newly installed packages (e.g. modules) are only available after apache has been restarted
                        apacheRestartNeeded = true;
                    }

                    RestartApacheIfNeeded();

                    ctx.Status("Saving the new active version so it can be restored...");

                    if (newVersion == currentPhpVersion)
                    {
                        return;
                    }
                    
                    try {
                        _phpConfig.PhpVersion = newVersion;

                        AnsiConsole.MarkupLine("Saving the new active version so it can be restored...[green1]Done[/]");
                    } catch {
                        AnsiConsole.MarkupLine("Saving the new active version so it can be restored...[red]Failed[/]");
                    }
                });

            AnsiConsole.MarkupLine("PHP Version has been set to " + newVersion);
        }

        // Converts the output of "apt list --installed" into a set of package names
        private static HashSet<string> ParsePackageNames(string aptOutput)
        {
            var packageNames = new HashSet<string>();

            foreach (string line in aptOutput.Split('\n'))
            {
                var name = line.Split('/')[0].Trim();

                if (name.Length > 0)
                {
                    packageNames.Add(name);
                }
            }

            return packageNames;
        }
    }
}
