namespace MikiRhino.OpenBim.Engines;

/// <summary>Linear and cubic conversion at the boundary between SI project geometry and the active document.</summary>
public readonly record struct ProjectUnits(double UnitsPerMetre)
{
    public double Length(double metres) => metres * UnitsPerMetre;
    public double VolumeM3(double documentVolume) => documentVolume / Math.Pow(UnitsPerMetre, 3);
}
