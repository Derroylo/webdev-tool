namespace WebDev.Tool.Helper
{
    public interface IExecCommand
    {
        string Exec(string command, bool isInteractive = false, bool disableJobControl = false, int timeoutInSeconds = 300);

        (int ExitCode, string Output) ExecWithExitCode(string command, bool isInteractive = false, bool disableJobControl = false, int timeoutInSeconds = 300);

        void ExecWithDirectOutput(string command, bool isInteractive = false, bool disableJobControl = false, string workingDirectory = "", bool useStreaming = false);
    }
}
