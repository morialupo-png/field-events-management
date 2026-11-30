using FieldEvents.Domain.Common;

namespace FieldEvents.Domain.Events;

/// <summary>WGS84 coordinates. Value object - validated on creation.</summary>
public sealed record GeoLocation
{
    public GeoLocation(double latitude, double longitude)
    {
        if (latitude is < -90 or > 90) throw new DomainException("Latitude must be between -90 and 90.");
        if (longitude is < -180 or > 180) throw new DomainException("Longitude must be between -180 and 180.");
        Latitude = latitude;
        Longitude = longitude;
    }

    public double Latitude { get; }
    public double Longitude { get; }
}
