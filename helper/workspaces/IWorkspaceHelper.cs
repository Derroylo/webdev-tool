namespace WebDev.Tool.Helper.Workspaces;

public interface IWorkspaceHelper
{
    bool ValidateWorkspaces();

    /// <summary>
    /// Validates that every non-main workspace with a webdev.yml has a parseable config file.
    /// </summary>
    bool ValidateWorkspaceConfigurations();

    bool PrepareWorkspaces();

    void EnableVhostConfigurations();
}