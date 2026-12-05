using FastEndpoints;
using FluentValidation;
using System.Text.Json;

namespace VectorZeroCombat.Api.Features.Results;

/// <summary>§11.4 result-row shape: enums are closed sets and the counters
/// must be non-negative — anything else is a malformed result, 400.</summary>
public sealed class FinishMatchValidator : Validator<FinishMatchRequest>
{
    public FinishMatchValidator()
    {
        // a missing enum binds to 0, which no member defines → Must fails → 400
        RuleFor(x => x.Winner).Must(w => Enum.IsDefined(w)).WithMessage("winner must be one of: player, ai, draw");
        RuleFor(x => x.EndCondition).Must(e => Enum.IsDefined(e)).WithMessage("endCondition must be one of: airfieldDestroyed, annihilation, surrender");
        RuleFor(x => x.Difficulty).Must(d => Enum.IsDefined(d)).WithMessage("difficulty must be one of: easy, medium, hard");
        RuleFor(x => x.DurationSeconds).GreaterThanOrEqualTo(0);
        RuleFor(x => x.TickCount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Stats).Must(s => s.ValueKind is JsonValueKind.Object or JsonValueKind.Null)
            .WithMessage("stats must be a JSON object");
    }
}
