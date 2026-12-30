namespace Gp200.Replica.Gateway;

/// <summary>S3: the native approval dialog (osascript), built and parsed without showing anything.</summary>
public sealed class ApprovalTests
{
    static readonly ApprovalRequest Request = new("GP-200 · Agente", "Escribir en 01-C: «Viejo \"A\"» -> «Nuevo\\B»");

    [Fact]
    public void The_dialog_offers_cancel_and_apply_defaults_to_cancel_and_gives_up_after_120_seconds()
    {
        string[] args = OsascriptApprover.Arguments(Request);
        Assert.Equal("-e", args[0]);
        string script = args[1];
        Assert.Contains("buttons {\"Cancelar\", \"Aplicar\"}", script);
        Assert.Contains("default button \"Cancelar\"", script);
        Assert.Contains("giving up after 120", script);
        Assert.Contains("«Viejo \\\"A\\\"» -> «Nuevo\\\\B»", script); // quotes and backslashes escaped
    }

    [Theory]
    [InlineData(0, "button returned:Aplicar, gave up:false\n", true)]
    [InlineData(0, "button returned:Cancelar, gave up:false", false)]
    [InlineData(0, "button returned:, gave up:true", false)]
    [InlineData(1, "execution error: User canceled. (-128)", false)]
    [InlineData(0, "", false)]
    public void Only_an_explicit_apply_approves(int exit, string output, bool approved) =>
        Assert.Equal(approved, OsascriptApprover.Approved(exit, output));

    [Fact]
    public async Task The_runner_gets_the_script_and_a_timeout_past_the_dialogs_own()
    {
        string[]? seen = null;
        TimeSpan timeout = default;
        var approver = new OsascriptApprover((args, wait, _) => { seen = args; timeout = wait; return Task.FromResult((0, "button returned:Aplicar, gave up:false")); });
        Assert.True(await approver.ApproveAsync(Request));
        Assert.Equal(OsascriptApprover.Arguments(Request), seen);
        Assert.True(timeout > TimeSpan.FromSeconds(OsascriptApprover.Seconds));
    }

    [Fact]
    public async Task A_runner_failure_or_timeout_is_a_no()
    {
        var approver = new OsascriptApprover((_, _, _) => throw new TimeoutException());
        Assert.False(await approver.ApproveAsync(Request));
    }
}
