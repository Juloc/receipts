using System.Text.Json.Nodes;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Forgets one learned sign, line fix or word fix of the person, as the delete services do. Dangerous: it always asks.</summary>
[Tool]
public sealed class ForgetLearned : Service<AiForget, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override Error? Validate(AiForget f)
    {
        var v = new Validator();
        if (f.What is not ("sign" or "line_fix" or "token_fix")) v.Fail("what", Validator.NotValid);
        if (f.What == "line_fix" && string.IsNullOrEmpty(f.Raw)) v.Fail("raw", Validator.Required);
        if (f.What == "token_fix" && string.IsNullOrEmpty(f.Wrong)) v.Fail("wrong", Validator.Required);
        if (f.What == "token_fix" && string.IsNullOrEmpty(f.Right)) v.Fail("right", Validator.Required);
        return v.Ok ? null : v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<AiForget> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var gone = c.In.What switch
        {
            "sign" => await LearningStore.ForgetSignAsync(c.Tx, c.UserId, c.In.Id, c.Ct),
            "line_fix" => await LearningStore.ForgetLineFixAsync(c.Tx, c.UserId, c.In.Id, c.In.Raw!, c.Ct),
            _ => await LearningStore.ForgetTokenFixAsync(c.Tx, c.UserId, c.In.Id, c.In.Wrong!, c.In.Right!, c.Ct),
        };
        if (gone is null) return Error.NotFound();
        c.Changed("delete", "learned", c.In.Id.ToString("D"), JsonNode.Parse(gone), null);
        return new None();
    }
}
