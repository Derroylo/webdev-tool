using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Spectre.Console;
using WebDev.Tool.Helper.Secrets;

namespace WebDev.Tool.Helper
{
    public class ExecCommand(ISecretsLoader _secretsLoader, IPtyHelper _ptyHelper) : IExecCommand
    {
        public string Exec(string command, bool isInteractive = false, bool disableJobControl = false, int timeoutInSeconds = 300)
        {
            return ExecWithExitCode(command, isInteractive, disableJobControl, timeoutInSeconds).Output;
        }

        public (int ExitCode, string Output) ExecWithExitCode(string command, bool isInteractive = false, bool disableJobControl = false, int timeoutInSeconds = 300)
        {
            var outputBuilder = new StringBuilder();
            var outputLock = new object();
            int exitCode = 0;

            using (System.Diagnostics.Process proc = new())
            {
                proc.StartInfo.FileName = "/bin/bash";
                proc.StartInfo.Arguments = "-c" + (isInteractive ? "i" : "") + " \"" + (disableJobControl ? "set +m; " : "") + command.Replace("\"", "\\\"") + " \"";
                proc.StartInfo.EnvironmentVariables["WEBDEV_DISABLE_HEADER"] = "true";
                proc.StartInfo.UseShellExecute = false;
                proc.EnableRaisingEvents = true;
                proc.StartInfo.RedirectStandardOutput = true;
                proc.StartInfo.RedirectStandardError = true;
                proc.StartInfo.RedirectStandardInput = true;

                proc.ErrorDataReceived += (sender, errorLine) =>
                {
                    if (errorLine.Data != null)
                    {
                        lock (outputLock)
                        {
                            outputBuilder.Append(errorLine.Data).Append('\n');
                        }
                    }
                };
                proc.OutputDataReceived += (sender, outputLine) =>
                {
                    if (outputLine.Data != null)
                    {
                        lock (outputLock)
                        {
                            outputBuilder.Append(outputLine.Data).Append('\n');
                        }
                    }
                };

                proc.Start();
                proc.BeginErrorReadLine();
                proc.BeginOutputReadLine();

                bool exited = proc.WaitForExit(timeoutInSeconds * 1000);

                if (!exited) {
                    proc.Kill();

                    string partialOutput;
                    lock (outputLock)
                    {
                        partialOutput = outputBuilder.ToString();
                    }

                    throw new Exception("Command '" + command + "' took longer then the timeout of " + timeoutInSeconds + "s. Check the output for clues on what went wrong: " + partialOutput);
                }

                // Parameterless WaitForExit makes sure all asynchronous output events have been processed
                proc.WaitForExit();
                exitCode = proc.ExitCode;
            }

            return (exitCode, outputBuilder.ToString().TrimEnd('\n'));
        }

        public void ExecWithDirectOutput(string command, bool isInteractive = false, bool disableJobControl = false, string workingDirectory = "", bool useStreaming = false)
        {
            // Load secrets for environment variables
            _secretsLoader.LoadEnvVarSecrets(false);

            // Prepare environment variables dictionary
            Dictionary<string, string> envVars = new Dictionary<string, string>();
            foreach (var secret in SecretsLoader.EnvVarSecrets)
            {
                envVars[secret.Key] = secret.Value;
            }

            if (useStreaming)
            {
                // Use stream-based method for better compatibility with Docker and other commands
                // that don't work well with PTY
                ExecWithStreamingOutput(command, isInteractive, disableJobControl, workingDirectory, envVars);
            }
            else
            {
                // Execute command using PTY to preserve all terminal formatting (default)
                _ptyHelper.ExecWithPty(command, isInteractive, disableJobControl, workingDirectory, envVars);
            }
        }

        private static void ExecWithStreamingOutput(string command, bool isInteractive = false, bool disableJobControl = false, string workingDirectory = "", Dictionary<string, string> additionalEnvVars = null)
        {
            using (System.Diagnostics.Process proc = new())
            {
                proc.StartInfo.FileName = "/bin/bash";
                proc.StartInfo.Arguments = "-c" + (isInteractive ? "i" : "") + " \"" + (disableJobControl ? "set +m; " : "") + command.Replace("\"", "\\\"") + " \"";
                proc.StartInfo.EnvironmentVariables["WEBDEV_DISABLE_HEADER"] = "true";
                proc.StartInfo.UseShellExecute = false;
                proc.EnableRaisingEvents = true;
                proc.StartInfo.RedirectStandardOutput = true;
                proc.StartInfo.RedirectStandardError = true;
                proc.StartInfo.RedirectStandardInput = true;

                // Set environment variables
                if (additionalEnvVars != null)
                {
                    foreach (var envVar in additionalEnvVars)
                    {
                        proc.StartInfo.EnvironmentVariables[envVar.Key] = envVar.Value;
                    }
                }

                // Set working directory if specified
                if (!string.IsNullOrEmpty(workingDirectory))
                {
                    proc.StartInfo.WorkingDirectory = workingDirectory;
                }

                proc.Start();

                // Stream output in real-time
                // Write directly to console to preserve formatting and support progress bars (carriage returns)
                proc.ErrorDataReceived += (sender, errorLine) => 
                { 
                    if (errorLine?.Data != null) 
                    {
                        // Write to stderr to preserve error stream semantics
                        System.Console.Error.WriteLine(errorLine.Data);
                    }
                };
                proc.OutputDataReceived += (sender, outputLine) => 
                { 
                    if (outputLine?.Data != null) 
                    {
                        // Write directly to stdout to preserve all formatting including progress bars
                        // This supports carriage returns (\r) used by progress bars
                        System.Console.Out.WriteLine(outputLine.Data);
                    }
                };

                proc.BeginErrorReadLine();
                proc.BeginOutputReadLine();

                // Parameterless WaitForExit makes sure all asynchronous output events have been processed
                proc.WaitForExit();
            }
        }
    }
}
