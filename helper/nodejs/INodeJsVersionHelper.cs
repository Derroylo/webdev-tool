using System.Collections.Generic;

namespace WebDev.Tool.Helper.NodeJs;

public record NodeJsVersionChoice(
    string Version,
    string Label,
    bool IsInstalled = false,
    bool IsCurrent = false,
    string LtsCodename = null,
    bool IsCustom = false
);

public interface INodeJsVersionHelper
{
    string GetCurrentNodeJSVersionOutput();
    string GetCurrentNodeJSVersion();
    List<string> GetAvailableNodeJSVersions();
    List<NodeJsVersionChoice> GetSelectableNodeJSVersions();
    void SetNewNodeJSVersion(string newVersion);
}
