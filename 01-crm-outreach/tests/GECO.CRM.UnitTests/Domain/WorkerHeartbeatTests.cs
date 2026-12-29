using GECO.CRM.Domain.Entities;

namespace GECO.CRM.UnitTests.Domain;

public class WorkerHeartbeatTests
{
    [Fact]
    public void Create_SetsFieldsAndLastBeatAtNow()
    {
        var before = DateTime.UtcNow;
        var heartbeat = WorkerHeartbeat.Create("OutboundMailWorker", "instance-1", "Ok", "3 inviate", 300, "1.0.0.0");
        var after = DateTime.UtcNow;

        Assert.Equal("OutboundMailWorker", heartbeat.WorkerName);
        Assert.Equal("instance-1", heartbeat.InstanceId);
        Assert.Equal("Ok", heartbeat.Status);
        Assert.Equal("3 inviate", heartbeat.LastTickSummary);
        Assert.Equal(300, heartbeat.TickIntervalSeconds);
        Assert.Equal("1.0.0.0", heartbeat.Version);
        Assert.InRange(heartbeat.LastBeatAt, before, after);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_NonPositiveTickInterval_Throws(int tickIntervalSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => WorkerHeartbeat.Create("Worker", "instance-1", "Ok", null, tickIntervalSeconds, "1.0"));
    }

    [Fact]
    public void RecordBeat_UpdatesInPlace_KeepsSameId()
    {
        var heartbeat = WorkerHeartbeat.Create("OutboundMailWorker", "instance-1", "Ok", "primo giro", 300, "1.0");
        var originalId = heartbeat.Id;
        var firstBeatAt = heartbeat.LastBeatAt;

        heartbeat.RecordBeat("instance-1", "Error", "errore di connessione SMTP", 300, "1.0");

        Assert.Equal(originalId, heartbeat.Id);
        Assert.Equal("Error", heartbeat.Status);
        Assert.Equal("errore di connessione SMTP", heartbeat.LastTickSummary);
        Assert.True(heartbeat.LastBeatAt >= firstBeatAt);
    }
}
