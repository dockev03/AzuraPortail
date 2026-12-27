using AzuraPortail.Core.Supervision;
using Xunit;

namespace AzuraPortail.Core.Tests.Supervision;

public sealed class SupervisionRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan _delay = SupervisionRules.AlertDelay;

    private static readonly ComponentCheck _down = new(ComponentStatus.Down, ComponentReasons.Unreachable);

    private static ComponentState New() => new()
    {
        StationId = Guid.NewGuid(),
        Component = Components.AzuraCast,
        Since = _now,
    };

    private static SupervisionAction Judge(
        ComponentState state, ComponentCheck check, int minute, bool expected = true, bool suppressed = false) =>
        SupervisionRules.Judge(state, check, expected, suppressed, _now.AddMinutes(minute), _delay);

    [Fact]
    public void One_alert_after_the_delay_then_one_recovery()
    {
        var state = New();

        Assert.Equal(SupervisionAction.None, Judge(state, _down, 0));
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 4));
        Assert.Equal(SupervisionAction.Alert, Judge(state, _down, 5));
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 60));
        Assert.Equal(SupervisionAction.Recovered, Judge(state, ComponentCheck.Ok, 61));
        Assert.Equal(SupervisionAction.None, Judge(state, ComponentCheck.Ok, 62));
    }

    [Fact]
    public void Short_failure_says_nothing()
    {
        var state = New();

        Judge(state, _down, 0);

        Assert.Equal(SupervisionAction.None, Judge(state, ComponentCheck.Ok, 4));
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 6));
    }

    [Fact]
    public void Fault_nobody_expects_is_neither_alerted_nor_recovered()
    {
        var state = New();

        Assert.Equal(SupervisionAction.None, Judge(state, _down, 0, expected: false));
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 90, expected: false));
        Assert.Equal(ComponentStatus.Down, state.Status);
        // Le direct commence : le délai part de là.
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 91));
        Assert.Equal(SupervisionAction.Alert, Judge(state, _down, 96));
        // Fin du direct, studio toujours éteint : pas de « retour à la normale » mensonger.
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 97, expected: false));
        Assert.Equal(SupervisionAction.None, Judge(state, ComponentCheck.Ok, 98));
    }

    [Fact]
    public void Suppressed_fault_waits_without_forgetting()
    {
        var state = New();

        Assert.Equal(SupervisionAction.None, Judge(state, _down, 0, suppressed: true));
        Assert.Equal(SupervisionAction.None, Judge(state, _down, 30, suppressed: true));
        Assert.Null(state.AlertedAt);
    }

    [Fact]
    public void Studio_is_offline_after_two_minutes_without_a_call()
    {
        Assert.Equal(ComponentCheck.Ok, SupervisionRules.AntennaLive([_now.AddSeconds(-119)], _now));
        Assert.Equal(
            ComponentStatus.Offline, SupervisionRules.AntennaLive([_now.AddMinutes(-2), null], _now).Status);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(true, true, ComponentReasons.Silence)]
    [InlineData(false, false, ComponentReasons.NotStreaming)]
    public void Encoder_must_stream_sound(bool streaming, bool silence, string? reason) =>
        Assert.Equal(reason, SupervisionRules.Encoder([Encoder(streaming, silence)], _now).Reason);

    [Fact]
    public void Backup_encoder_covers_the_main_one_and_old_states_do_not_count()
    {
        var backup = Encoder(streaming: true, silence: false);

        Assert.Equal(ComponentCheck.Ok, SupervisionRules.Encoder([Encoder(false, false), backup], _now));
        backup.ReceivedAt = _now.AddMinutes(-3);
        Assert.Equal(ComponentReasons.Offline, SupervisionRules.Encoder([backup], _now).Reason);
        Assert.Equal(ComponentReasons.Offline, SupervisionRules.Encoder([], _now).Reason);
    }

    private static EncoderState Encoder(bool streaming, bool silence) => new()
    {
        StationId = Guid.NewGuid(),
        DeviceId = Guid.NewGuid(),
        Streaming = streaming,
        Silence = silence,
        ReceivedAt = _now,
    };
}
