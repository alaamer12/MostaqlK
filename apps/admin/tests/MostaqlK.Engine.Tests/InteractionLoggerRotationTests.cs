using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class InteractionLoggerRotationTests
{
    [Fact]
    public void Append_rotates_at_the_size_bound_and_retains_a_fixed_number_of_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-log-rotation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "interaction-log.txt");
        try
        {
            File.WriteAllText(path, new string('x', (int)InteractionLogger.MaximumLogFileBytes));
            for (var index = 1; index <= InteractionLogger.RetainedLogFiles; index++)
            {
                File.WriteAllText($"{path}.{index}", $"old-{index}");
            }

            InteractionLogger.AppendLine(PlainString.From(path), PlainString.From("next-line\n"));

            Assert.Equal("next-line\n", File.ReadAllText(path));
            Assert.Equal(InteractionLogger.MaximumLogFileBytes, new FileInfo($"{path}.1").Length);
            Assert.Equal("old-1", File.ReadAllText($"{path}.2"));
            Assert.Equal("old-4", File.ReadAllText($"{path}.5"));
            Assert.False(File.Exists($"{path}.6"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
