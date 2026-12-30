namespace LocalAI.Core.Abstractions;

public interface ISecretStore
{
    void SetSecret(string key, string value);
    string? GetSecret(string key);
    void DeleteSecret(string key);
    IReadOnlyList<string> ListKeys();
}
