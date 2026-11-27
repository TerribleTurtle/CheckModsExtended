using System;
using System.Threading;
using System.Threading.Tasks;
using CheckModsExtended.Services.Interfaces;
using Spectre.Console;

namespace CheckModsExtended.Services.UI;

/// <summary>
/// Spectre.Console implementation of <see cref="IProgressRenderer"/>.
/// </summary>
public sealed class ProgressRenderer : IProgressRenderer
{
    /// <inheritdoc />
    public async Task RunForgeQueryProgressAsync(
        int total,
        Func<Action<int>, Task> work,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        await CreateForgeProgress()
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask($"[grey]Querying Forge API (0/{total})[/]", maxValue: total);
                await work(current =>
                {
                    task.Value = current;
                    task.Description = $"[grey]Querying Forge API ({current}/{total})[/]";
                });
                task.Value = task.MaxValue;
                task.Description = $"[grey]Querying Forge API ({total}/{total})[/]";
                task.StopTask();
            });
    }

    /// <inheritdoc />
    public async Task<T> RunForgeQueryProgressAsync<T>(
        int total,
        Func<Action<int>, Task<T>> work,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await CreateForgeProgress()
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask($"[grey]Querying Forge API (0/{total})[/]", maxValue: total);
                var result = await work(current =>
                {
                    task.Value = current;
                    task.Description = $"[grey]Querying Forge API ({current}/{total})[/]";
                });
                task.Value = task.MaxValue;
                task.Description = $"[grey]Querying Forge API ({total}/{total})[/]";
                task.StopTask();
                return result;
            });
    }

    private static Progress CreateForgeProgress()
    {
        return AnsiConsole
            .Progress()
            .Columns(
                new SpinnerColumn(Spinner.Known.Dots) { Style = Style.Parse("blue") },
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn()
            );
    }
}
