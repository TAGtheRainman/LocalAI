using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LocalAI.Core.Abstractions;

namespace LocalAI.App.Platform;

public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _secretsPath;
    private readonly Lock _lock = new();

    public DpapiSecretStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _secretsPath = Path.Combine(dataDirectory, "secrets.dat");
    }

    public void SetSecret(string key, string value)
    {
        lock (_lock)
        {
            var dict = LoadAll();
            dict[key] = value;
            SaveAll(dict);
        }
    }

    public string? GetSecret(string key)
    {
        lock (_lock)
        {
            var dict = LoadAll();
            return dict.TryGetValue(key, out var val) ? val : null;
        }
    }

    public void DeleteSecret(string key)
    {
        lock (_lock)
        {
            var dict = LoadAll();
            if (dict.Remove(key))
            {
                SaveAll(dict);
            }
        }
    }

    public IReadOnlyList<string> ListKeys()
    {
        lock (_lock)
        {
            return LoadAll().Keys.ToList();
        }
    }

    private Dictionary<string, string> LoadAll()
    {
        if (!File.Exists(_secretsPath))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var encrypted = File.ReadAllBytes(_secretsPath);
            var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(decrypted);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveAll(Dictionary<string, string> dict)
    {
        var json = JsonSerializer.Serialize(dict);
        var plain = Encoding.UTF8.GetBytes(json);
        var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(_secretsPath, encrypted);
    }
}
