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
        // Only the scanner executable receives the token, not the build or its project targets.
        if (!scanner || Path.GetFileNameWithoutExtension(executable) != "dotnet-sonarscanner")
            info.Environment.Remove("SONAR_TOKEN");
        return info;
    }

    public static string Run(string executable, string[] args, bool scanner = false)
    {
        using var child = new Process { StartInfo = StartInfo(executable, args, scanner) };
        child.Start();
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        child.WaitForExit();
        string[] streams = Task.WhenAll(output, error).GetAwaiter().GetResult();
        if (scanner)
        {
            // The scanner may print credentials in fault diagnostics. Do not forward its streams.
            if (child.ExitCode != 0)
                throw new InvalidDataException($"sonar scanner {args.FirstOrDefault()} exited {child.ExitCode}");
            return "";
        }
        if (child.ExitCode != 0)
            throw new InvalidDataException($"{executable} exited {child.ExitCode}\n{streams[0]}\n{streams[1]}");
        return streams[0];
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
