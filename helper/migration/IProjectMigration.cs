using System.Collections.Generic;
using System.IO;

namespace WebDev.Tool.Helper.Migration;

public class MigrationContext
{
    public required string WorkspaceName { get; init; }
    public required string WorkspacePath { get; init; }
    public string DevContainerDir => Path.Combine(WorkspacePath, ".devcontainer");
    public bool DryRun { get; init; }
    public bool Debug { get; init; }
    public List<string> Changes { get; } = [];
}

public interface IProjectMigration
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    int Order { get; }

    /// <summary>
    /// Applies the migration to the given workspace context.
    /// Returns true if any changes were made (or would be made in dry-run mode).
    /// </summary>
    bool Apply(MigrationContext context);
}
