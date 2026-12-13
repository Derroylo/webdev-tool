using System.Threading.Tasks;

namespace WebDev.Tool.Helper.Internal;

public interface IUpdateHelper
{
    string CurrentVersion { get; }
    bool IsBetaChannel { get; }
    Task<string> GetLatestVersion(bool forceUpdate = false, bool? beta = null);
    bool IsUpdateAvailable(bool? beta = null);
    Task<bool> UpdateToLatestRelease(bool? beta = null);
}
