namespace AzuraCastSimulator;

/// <summary>Horloge du simulateur : avançable à la main et accélérable.</summary>
public sealed class SimClock(TimeProvider real)
{
    private DateTimeOffset _anchorSim = real.GetUtcNow();
    private DateTimeOffset _anchorReal = real.GetUtcNow();
    private double _speed = 1;

    public DateTimeOffset Now => _anchorSim + ((real.GetUtcNow() - _anchorReal) * _speed);

    public double Speed
    {
        get => _speed;
        set
        {
            Anchor(Now);
            _speed = value;
        }
    }

    public void Advance(TimeSpan duration) => Anchor(Now + duration);

    private void Anchor(DateTimeOffset simulated)
    {
        _anchorSim = simulated;
        _anchorReal = real.GetUtcNow();
    }
}
