using System;
using AstroMessengers.NINA.Plugin.Alerts;
using NINA.Astrometry;
using NINA.Sequencer.Container;

namespace AstroMessengers.NINA.Plugin.Sequencer;

/// <summary>
/// Builds the target NINA observes an event with: a clone of one of the user's own target templates
/// (so it runs the way they want a transient taken: slew and center, autofocus or not, the filters and
/// exposures of their choice), named after the event and pointed at its J2000 position. Nothing else
/// of the template is changed.
/// </summary>
public static class TransientTargetBuilder {
    public sealed class BuildException : Exception {
        public BuildException(string message) : base(message) { }
    }

    public static DeepSkyObjectContainer Build(IDeepSkyObjectContainer template, TransientAlert alert) {
        if (!alert.HasPosition) throw new BuildException("The event has no position.");
        if (template.Clone() is not DeepSkyObjectContainer container) {
            throw new BuildException("The chosen template is not a target container.");
        }
        container.Name = $"Transient {alert.Name}";
        var target = container.Target;
        target.TargetName = alert.Name;
        target.InputCoordinates.Coordinates = new Coordinates(
            Angle.ByDegree(alert.RaDegrees!.Value), Angle.ByDegree(alert.DecDegrees!.Value), Epoch.J2000);
        return container;
    }
}
