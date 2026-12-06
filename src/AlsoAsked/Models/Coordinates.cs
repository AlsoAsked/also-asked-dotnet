namespace AlsoAsked;

/// <summary>A location to search from, in decimal degrees.</summary>
public sealed class Coordinates
{
    /// <summary>Creates coordinates.</summary>
    /// <param name="latitude">The latitude, -90 to 90; the server checks the range.</param>
    /// <param name="longitude">The longitude, -180 to 180; the server checks the range.</param>
    /// <exception cref="InvalidArgumentException">A value is NaN or infinite (when the search is sent).</exception>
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
