namespace WebDev.Tool.Helper.Proxy;

public interface ITraefikHelper
{
    bool UsesGlobalTraefik();
    bool EnsureGlobalTraefikRunning(bool debug = false);
    bool StopGlobalTraefik(bool debug = false);
    bool StopGlobalTraefikIfUnused(string excludingProjectName = null, bool debug = false);
    bool CreateTraefikConfig(bool debug = false);
    void RemoveProjectTraefikConfig(string projectName, bool debug = false);
    bool RootCaExists();
    string GetRootCaCertPath();
    bool RecreateCertificates(bool recreateRootCa = false, bool debug = false);
    bool InstallRootCa(bool debug = false);
}
