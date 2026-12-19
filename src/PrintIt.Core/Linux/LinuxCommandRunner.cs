using System;
using System.Diagnostics;

namespace PrintIt.Core.Linux
{
    internal interface ILinuxCommandRunner
    {
        string Run(string executable, params string[] arguments);
    }

    internal sealed class LinuxCommandException : InvalidOperationException
    {
        public LinuxCommandException(string executable, int exitCode, string output, string error)
            : base($"{executable} failed with exit code {exitCode}: {error.Trim()} {output.Trim()}".Trim())
        {
            ExitCode = exitCode;
            StandardError = error;
        }

        public int ExitCode { get; }

        public string StandardError { get; }
    }

    internal sealed class LinuxCommandRunner : ILinuxCommandRunner
    {
        public string Run(string executable, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.Environment["LC_ALL"] = "C";
            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Could not start {executable}.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)TimeSpan.FromMinutes(2).TotalMilliseconds))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new TimeoutException($"{executable} did not finish within two minutes.");
            }

            string output = stdout.GetAwaiter().GetResult();
            string error = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new LinuxCommandException(executable, process.ExitCode, output, error);
            return output;
        }
    }
}
