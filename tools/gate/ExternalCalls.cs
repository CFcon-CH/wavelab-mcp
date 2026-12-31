using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace WaveLab.Gate;

public static class ExternalCalls
{
    public static ProcessStartInfo StartInfo(string executable, IEnumerable<string> args, bool scanner)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            info.ArgumentList.Add(arg);
        if (!scanner)
            info.Environment.Remove("SONAR_TOKEN");
        return info;
    }

    public static string Run(string executable, string[] args, bool scanner = false)
    {
        // Only the scanner executable receives the token, not the build or its project targets.
        bool receivesToken = scanner && Path.GetFileNameWithoutExtension(executable) == "dotnet-sonarscanner";
        using var child = Process.Start(StartInfo(executable, args, receivesToken))
            ?? throw new InvalidOperationException($"Could not start {executable}.");
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        child.WaitForExit();
        if (scanner)
        {
            // The scanner may print credentials in fault diagnostics. Do not forward its streams.
            if (child.ExitCode != 0)
                throw new InvalidDataException($"sonar scanner {args.FirstOrDefault()} exited {child.ExitCode}");
        }
        else if (child.ExitCode != 0)
        {
            throw new InvalidDataException($"{executable} exited {child.ExitCode}\n{output.GetAwaiter().GetResult()}\n{error.GetAwaiter().GetResult()}");
        }
        return output.GetAwaiter().GetResult();
    }

    public static Uri SonarUri(string endpoint, params (string Key, string Value)[] parameters)
    {
        var query = string.Join('&', parameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return new UriBuilder("https", "sonarcloud.io") { Path = endpoint, Query = query }.Uri;
    }

    public static JsonElement GetSonar(HttpClient client, string token, string endpoint,
        params (string Key, string Value)[] parameters)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, SonarUri(endpoint, parameters));
        if (token.Length != 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = client.Send(request);
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException($"sonar API {endpoint}: HTTP {(int)response.StatusCode}");
        using var body = response.Content.ReadAsStream();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }
}
