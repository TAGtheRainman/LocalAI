using LocalAI.Core.Abstractions;
using LocalAI.Core.Models;

namespace LocalAI.Core.Services;

public sealed class CuratedCatalogService : IModelRegistry
{
    private const long Gb = 1024L * 1024 * 1024;
    private const long Mb = 1024L * 1024;

    private static readonly IReadOnlyList<CatalogModel> CuratedModels =
    [
        new(
            Id: "llama-3.2-3b-instruct",
            Name: "Llama 3.2 3B Instruct",
            Purposes: ["General", "Research"],
            Quantization: "Q4_K_M",
            SizeBytes: 2048 * Mb,
            MinVramBytes: 3 * Gb,
            MinRamBytes: 6 * Gb,
            HuggingFaceRepo: "bartowski/Llama-3.2-3B-Instruct-GGUF",
            FileName: "Llama-3.2-3B-Instruct-Q4_K_M.gguf",
            Description: "Fast, lightweight starter model for everyday chat and quick summaries."
        ),
        new(
            Id: "phi-4-mini-instruct",
            Name: "Phi-4 Mini Instruct",
            Purposes: ["General", "Coding", "Research"],
            Quantization: "Q4_K_M",
            SizeBytes: 2560 * Mb,
            MinVramBytes: 4 * Gb,
            MinRamBytes: 8 * Gb,
            HuggingFaceRepo: "bartowski/microsoft_Phi-4-mini-instruct-GGUF",
            FileName: "microsoft_Phi-4-mini-instruct-Q4_K_M.gguf",
            Description: "Compact reasoning and coding model tuned for low-VRAM laptops."
        ),
        new(
            Id: "qwen2.5-coder-7b-instruct",
            Name: "Qwen 2.5 Coder 7B Instruct",
            Purposes: ["Coding"],
            Quantization: "Q4_K_M",
            SizeBytes: 4800 * Mb,
            MinVramBytes: 6 * Gb,
            MinRamBytes: 12 * Gb,
            HuggingFaceRepo: "Qwen/Qwen2.5-Coder-7B-Instruct-GGUF",
            FileName: "qwen2.5-coder-7b-instruct-q4_k_m.gguf",
            Description: "Strong local code generation, refactoring, and debugging assistant."
        ),
        new(
            Id: "qwen2.5-7b-instruct",
            Name: "Qwen 2.5 7B Instruct",
            Purposes: ["General", "Research"],
            Quantization: "Q4_K_M",
            SizeBytes: 4800 * Mb,
            MinVramBytes: 6 * Gb,
            MinRamBytes: 12 * Gb,
            HuggingFaceRepo: "Qwen/Qwen2.5-7B-Instruct-GGUF",
            FileName: "qwen2.5-7b-instruct-q4_k_m.gguf",
            Description: "Balanced 7B general and document-research model with solid instruction following."
        ),
        new(
            Id: "qwen2.5-14b-instruct",
            Name: "Qwen 2.5 14B Instruct",
            Purposes: ["General", "Coding", "Research"],
            Quantization: "Q4_K_M",
            SizeBytes: 9000 * Mb,
            MinVramBytes: 12 * Gb,
            MinRamBytes: 16 * Gb,
            HuggingFaceRepo: "Qwen/Qwen2.5-14B-Instruct-GGUF",
            FileName: "qwen2.5-14b-instruct-q4_k_m.gguf",
            Description: "High-accuracy model for complex coding and multi-document synthesis."
        ),
        new(
            Id: "nomic-embed-text-v1.5",
            Name: "Nomic Embed Text v1.5",
            Purposes: ["Research"],
            Quantization: "Q8_0",
            SizeBytes: 150 * Mb,
            MinVramBytes: 512 * Mb,
            MinRamBytes: 2 * Gb,
            HuggingFaceRepo: "nomic-ai/nomic-embed-text-v1.5-GGUF",
            FileName: "nomic-embed-text-v1.5.Q8_0.gguf",
            Description: "Lightweight local embedding model for offline document & codebase RAG."
        )
    ];

    public string Name => "Curated";

    public CatalogModel? FindById(string id)
        => CuratedModels.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public Task<IReadOnlyList<CatalogModel>> SearchAsync(string? query, string? purpose, CancellationToken ct = default)
    {
        IEnumerable<CatalogModel> items = CuratedModels;
        if (!string.IsNullOrWhiteSpace(purpose) && !purpose.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            items = items.Where(m => m.Purposes.Any(p => p.Equals(purpose, StringComparison.OrdinalIgnoreCase)));
        }
        if (!string.IsNullOrWhiteSpace(query))
        {
            items = items.Where(m =>
                m.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult<IReadOnlyList<CatalogModel>>(items.ToList());
    }

    public IReadOnlyList<EvaluatedCatalogModel> GetEvaluated(
        HardwareInfo hardware,
        string modelsDirectory,
        string? purpose = null,
        int contextLength = 4096)
    {
        IEnumerable<CatalogModel> items = CuratedModels;
        if (!string.IsNullOrWhiteSpace(purpose) && !purpose.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            items = items.Where(m => m.Purposes.Any(p => p.Equals(purpose, StringComparison.OrdinalIgnoreCase)));
        }

        var evaluated = items.Select(model =>
        {
            var fit = HardwareFitEvaluator.Evaluate(model, hardware, contextLength);
            var candidatePath = Path.Combine(modelsDirectory, model.FileName);
            var installed = File.Exists(candidatePath);
            return new EvaluatedCatalogModel(model, fit, installed, installed ? candidatePath : null);
        }).ToList();

        // Also detect any custom .gguf files dropped into modelsDirectory
        if (Directory.Exists(modelsDirectory))
        {
            var curatedNames = CuratedModels
                .Select(m => m.FileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var filePath in Directory.EnumerateFiles(modelsDirectory, "*.gguf", SearchOption.TopDirectoryOnly))
            {
                var fileName = Path.GetFileName(filePath);
                if (curatedNames.Contains(fileName)) continue;

                var info = new FileInfo(filePath);
                var customModel = new CatalogModel(
                    Id: "local:" + fileName,
                    Name: Path.GetFileNameWithoutExtension(fileName),
                    Purposes: ["General", "Coding", "Research"],
                    Quantization: "Local GGUF",
                    SizeBytes: info.Length,
                    MinVramBytes: info.Length,
                    MinRamBytes: Math.Max(2 * Gb, info.Length),
                    HuggingFaceRepo: "local-disk",
                    FileName: fileName,
                    Description: "Custom local GGUF model detected in models/ folder.");

                var fit = HardwareFitEvaluator.Evaluate(customModel, hardware, contextLength);
                evaluated.Insert(0, new EvaluatedCatalogModel(customModel, fit, true, filePath));
            }
        }

        return evaluated;
    }
}
