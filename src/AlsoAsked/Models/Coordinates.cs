namespace AlsoAsked;

/// <summary>A location to search from, in decimal degrees.</summary>
/// <remarks>
/// A latitude or longitude that is NaN or infinite isn't checked here: <see cref="AlsoAskedClient.PerformSearchAsync"/>
/// and <see cref="AlsoAskedClient.StartSearchAsync"/> throw <see cref="InvalidArgumentException"/> when they are given
/// such coordinates.
/// </remarks>
public sealed class Coordinates
{
    /// <summary>Creates coordinates.</summary>
    /// <param name="latitude">The latitude, -90 to 90; the server checks the range.</param>
    /// <param name="longitude">The longitude, -180 to 180; the server checks the range.</param>
    public Coordinates(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>Gets the latitude, -90 to 90.</summary>
    public double Latitude { get; }

    /// <summary>Gets the longitude, -180 to 180.</summary>
    public double Longitude { get; }
}
