using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace WebDev.Tool.Helper.Migration.Migrations;

public class RemoveAllowPreReleasesMigration : IProjectMigration
{
    public string Id => "remove-allow-prereleases";
    public string Name => "Remove allowPreReleases from webdev.yml";
    public string Description => "Removes the deprecated 'allowPreReleases' field from .devcontainer/webdev.yml.";
    public int Order => 10;

    public bool Apply(MigrationContext context)
    {
        var webdevFile = Path.Combine(context.DevContainerDir, "webdev.yml");
        if (!File.Exists(webdevFile))
        {
            return false;
        }

        var lines = File.ReadAllLines(webdevFile).ToList();
        var originalCount = lines.Count;

        lines.RemoveAll(line => Regex.IsMatch(line, @"^\s*allowPreReleases\s*:", RegexOptions.IgnoreCase));

        if (lines.Count == originalCount)
        {
            return false;
        }

        context.Changes.Add("Removed deprecated 'allowPreReleases' from .devcontainer/webdev.yml");

        if (!context.DryRun)
        {
            File.WriteAllLines(webdevFile, lines);
        }

        return true;
    }
}
