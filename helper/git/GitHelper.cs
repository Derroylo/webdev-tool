using System;
using System.Diagnostics;
using Spectre.Console;

namespace WebDev.Tool.Helper.git;

/// <summary>
/// Git operations are executed via the git CLI instead of LibGit2Sharp.
/// LibGit2Sharp ships a native libgit2 library that macOS Gatekeeper blocks because it is not signed/notarized.
/// Using the installed git binary also lets git handle authentication itself (credential helpers such as the
/// macOS keychain, SSH keys, ssh-agent) and prompt for missing credentials directly on the terminal.
/// </summary>
public class GitHelper : IGitHelper
{
    public bool CloneRepository(string repoUrl, string targetFolder)
    {
        return RunGit("clone", "clone", repoUrl, targetFolder);
    }

    public bool CheckoutBranch(string repoPath, string branchName)
    {
        // "git checkout <name>" also creates a local tracking branch if only origin/<name> exists
        return RunGit("checkout", "-C", repoPath, "checkout", branchName);
    }

    private static bool RunGit(string operation, params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo("git")
            {
                UseShellExecute = false
            };

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            // stdin/stdout/stderr are inherited on purpose: git can ask for credentials and shows its own
            // progress and error messages to the user.
            using var process = Process.Start(startInfo);
            if (process == null)
            {
                AnsiConsole.MarkupLine("[red]Error:[/] Could not start git.");

                return false;
            }

            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] git {Markup.Escape(operation)} failed with exit code {process.ExitCode}.");

                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            // e.g. git is not installed or not in PATH
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");

            return false;
        }
    }
}
