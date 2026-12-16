namespace WebDev.Tool.Helper.Migration;

public interface IMigrationHelper
{
    bool HasPendingMigrations();
    bool RunMigrations(bool dryRun = false, bool debug = false);
}
