using System.Collections.Generic;

namespace WebDev.Tool.Helper.Mysql;

public class MysqlBackupInfo
{
    public required string ServiceName { get; init; }
    public required string ProjectName { get; init; }
    public required string BackupFilePath { get; init; }
    public bool WasRunning { get; init; }
}

public interface IMysqlHelper
{
    List<string> GetDatabaseServices(string composeFile);
    string FindContainerId(string projectName, string serviceName);
    bool IsContainerRunning(string containerId);
    bool ExportDatabase(string containerId, string outputFilePath, string database = null, bool compress = true, bool debug = false);
    bool ImportDatabase(string containerId, string inputFilePath, string database = null, bool debug = false);
    List<MysqlBackupInfo> BackupWorkspaceDatabases(string workspacePath, string projectName, bool debug = false);
    bool RestoreWorkspaceDatabases(string workspacePath, List<MysqlBackupInfo> backups, bool debug = false);
}
