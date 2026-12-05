/*
# Code Diff

A control neuron: a multi-file diff viewer with Roslyn diagnostic markers, automated code review loop status, and inline comments.
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>Multi-file code diff and inline review control neuron (<c>control.codeDiff</c>).</summary>
[Neuron("control.codeDiff")]
[Publishes(typeof(DiffUpdated))]
[Publishes(typeof(DiffCommentAdded))]
public sealed class DiffNeuron : ControlNeuron<CodeDiffState, CodeDiffProps>, IDiffControl
{
    /// <summary>Replaces the active diff files, review round counter, and verdict.</summary>
    [On]
    public Task SetDiff(SetDiff command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Files);
        ArgumentOutOfRangeException.ThrowIfLessThan(command.ReviewRound, 1, nameof(command));
        ArgumentOutOfRangeException.ThrowIfLessThan(command.MaxRounds, 1, nameof(command));

        var verdict = Enum.TryParse<DiffVerdict>(command.Verdict, ignoreCase: true, out var parsed)
            ? parsed
            : throw new ArgumentException($"Unsupported diff verdict '{command.Verdict}'.", nameof(command));

        var files = command.Files.ToArray();
        return Show(
            State with
            {
                Files = files,
                ReviewRound = command.ReviewRound,
                MaxRounds = command.MaxRounds,
                Verdict = verdict,
            },
            new DiffUpdated(files.Length, command.ReviewRound, command.MaxRounds, verdict));
    }

    /// <summary>Adds an inline review comment to a file and line.</summary>
    [On]
    public Task AddInlineComment(AddInlineComment command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.FilePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(command.LineNumber, 1, nameof(command));
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Body);

        var author = ResolveAuthor(Context.Caller, command.Author);
        if (string.IsNullOrWhiteSpace(author))
        {
            throw new ArgumentException("Comment author is required.", nameof(command));
        }

        var filePath = command.FilePath.Trim();
        var body = command.Body.Trim();
        var id = string.Create(CultureInfo.InvariantCulture, $"comment-{State.Comments.Count + 1}");
        var comment = new DiffCommentEntry(id, filePath, command.LineNumber, author, body);

        return Show(
            State with { Comments = [.. State.Comments, comment] },
            new DiffCommentAdded(id, filePath, command.LineNumber, author));
    }

    private static string? ResolveAuthor(DigitalBrain.Access.Caller? caller, string? fallbackAuthor)
    {
        if (!string.IsNullOrWhiteSpace(caller?.For?.Account))
        {
            return caller.For.Account.Trim();
        }
        if (caller?.Actor is DigitalBrain.Access.Actor.Person person && !string.IsNullOrWhiteSpace(person.Principal))
        {
            return person.Principal.Trim();
        }
        if (caller?.Actor is DigitalBrain.Access.Actor.Agent agent && !string.IsNullOrWhiteSpace(agent.For.Principal))
        {
            return agent.For.Principal.Trim();
        }
        if (caller?.Actor is DigitalBrain.Access.Actor.Module module && !string.IsNullOrWhiteSpace(module.Id))
        {
            return module.Id.Trim();
        }
        return string.IsNullOrWhiteSpace(fallbackAuthor) ? null : fallbackAuthor.Trim();
    }

    protected override View Render(CodeDiffState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(Key, new CodeDiffView(Key, state.Files, state.ReviewRound, state.MaxRounds, state.Verdict, state.Comments));
    }
}
