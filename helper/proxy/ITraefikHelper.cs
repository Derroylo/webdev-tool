namespace WebDev.Tool.Helper.Proxy;

public interface ITraefikHelper
{
    bool CreateTraefikConfig(bool debug = false);
    bool RootCaExists();
    string GetRootCaCertPath();
    bool RecreateCertificates(bool recreateRootCa = false, bool debug = false);
    bool InstallRootCa(bool debug = false);
}
