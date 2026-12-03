using AstroMessengers.NINA.Plugin.Alerts;
using NINA.Profile.Interfaces;

namespace AstroMessengers.NINA.Plugin.Sequencer;

/// <summary>The active NINA profile's site, as the alert decision reads it.</summary>
public static class ProfileSite {
    /// <summary>Null when the profile has no site (latitude and longitude both 0, NINA's blank profile).</summary>
    public static ObservingSite? From(IProfileService profileService) {
        var astrometry = profileService.ActiveProfile?.AstrometrySettings;
        if (astrometry is null) return null;
        if (astrometry.Latitude == 0 && astrometry.Longitude == 0) return null;
        var horizon = astrometry.Horizon;
        return new ObservingSite(astrometry.Latitude, astrometry.Longitude,
            horizon is null ? null : azimuth => horizon.GetAltitude(azimuth));
    }
}
