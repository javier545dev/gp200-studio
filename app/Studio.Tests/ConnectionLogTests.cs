using Xunit;

namespace Gp200.Replica;

public sealed class ConnectionLogTests
{
    [Fact]
    public void Test_assembly_redirects_the_log_away_from_the_users_real_file()
    {
        Assert.Equal(TestLogIsolation.LogPath, ConnectionLog.Path);
        Assert.NotEqual(ConnectionLog.DefaultPath, ConnectionLog.Path);
        Assert.EndsWith(Path.Combine("Library", "Logs", "GP200 Editor", "conexion.log"), ConnectionLog.DefaultPath);
    }

    [Fact]
    public void Write_appends_to_the_redirected_file_and_leaves_the_real_log_untouched()
    {
        var real = new FileInfo(ConnectionLog.DefaultPath);
        long? realBefore = real.Exists ? real.Length : null;
        DateTime? realStamp = real.Exists ? real.LastWriteTimeUtc : null;
        string marker = $"isolation-check {Guid.NewGuid()}";

        ConnectionLog.Write(marker, null);

        Assert.Contains(marker, File.ReadAllText(TestLogIsolation.LogPath));
        real.Refresh();
        Assert.Equal(realBefore, real.Exists ? real.Length : null);
        Assert.Equal(realStamp, real.Exists ? real.LastWriteTimeUtc : null);
    }

    [Theory]
    [InlineData("/tmp/set.log", "/tmp/env.log", "/tmp/set.log")]
    [InlineData(null, "/tmp/env.log", "/tmp/env.log")]
    [InlineData("", "/tmp/env.log", "/tmp/env.log")]
    [InlineData(null, "  ", null)]
    [InlineData(null, null, null)]
    public void Path_prefers_the_setter_then_GP200_CONNECTION_LOG_then_the_default(string? set, string? env, string? expected) =>
        Assert.Equal(expected ?? ConnectionLog.DefaultPath, ConnectionLog.Resolve(set, env));
}
