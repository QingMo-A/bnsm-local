using System.Text.Json;

internal static class QinModelFixture
{
    internal static async Task Run(string root, string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!folder.StartsWith("I:\\BnsmModernWork\\Verification\\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Isolated verification required");
        Directory.CreateDirectory(folder);
        await using var runtime = new LocalRuntime(root, Path.Combine(folder, "saves"), 0, 0, 0, false);
        CompetitiveRegression.Prepare(runtime);
        var player = runtime.Store.All().Single();
        if (!player.CardIds.Contains(20108))
        {
            player.CardIds.Add(20108);
            player.CardStates[(ulong)player.CardIds.Count] = new() { Level = 99, Enchant = 5, ActiveSkills = [99,99], PassiveSkills = [99,99,99,99,99] };
        }
        runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder, "endpoints.json"), JsonSerializer.Serialize(new { directoryPort = runtime.DirectoryPort }));
        await Task.Delay(TimeSpan.FromMinutes(30));
    }
}
