using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NINA.Core.Enum;
using NINA.Sequencer.Conditions;
using NINA.Sequencer.Container;
using NINA.Sequencer.Interfaces;
using NINA.Sequencer.SequenceItem;
using NINA.Sequencer.SequenceItem.FilterWheel;
using NINA.Sequencer.SequenceItem.Imaging;
using NINA.Sequencer.SequenceItem.Utility;

namespace AstroMessengers.NINA.Plugin.Sequencer;

/// <summary>
/// What a target template does, read from its own instructions: the trigger never sets exposures,
/// filters or counts, the template does. Shown under the trigger's template picker, and used to leave
/// out the templates that take no exposure (NINA's empty "Deep Sky Object Instruction Set").
/// </summary>
public static class TemplateSummary {
    /// <summary>Whether any enabled instruction of the template, at any depth, takes an exposure.</summary>
    public static bool TakesExposures(ISequenceContainer container) =>
        Enabled(container.Items).Any(item => item switch {
            ISequenceContainer c  => TakesExposures(c),
            _                     => ExposureSeconds(item) is not null,
        });

    /// <summary>"Slew, center and rotate · Run Autofocus · Start Guiding · 20×300 s L", in the template's order.</summary>
    public static string Describe(ISequenceContainer container) => string.Join(" · ", Steps(container));

    private static IEnumerable<string> Steps(ISequenceContainer container) {
        foreach (var item in Enabled(container.Items)) {
            switch (item) {
                case Annotation:
                    break;
                case ISequenceContainer c when Enabled(c.Items).Select(ExposureSeconds).FirstOrDefault(s => s is not null) is { } seconds:
                    yield return Exposures(c, seconds);
                    break;
                case ISequenceContainer c:
                    foreach (var step in Steps(c)) yield return step;
                    break;
                case not ISequenceContainer when ExposureSeconds(item) is { } seconds:
                    yield return $"1×{Seconds(seconds)}";
                    break;
                case SwitchFilter:
                    break; // named with the exposures it precedes
                default:
                    yield return item.Name;
                    break;
            }
        }
    }

    /// <summary>A block of exposures (Smart Exposure, Take Many Exposures, or a container looping one).</summary>
    private static string Exposures(ISequenceContainer block, double seconds) {
        var loop = (block as IConditionable)?.Conditions.OfType<LoopCondition>().FirstOrDefault();
        var filter = Enabled(block.Items).OfType<SwitchFilter>().FirstOrDefault()?.Filter?.Name;
        var count = loop is null ? "" : $"{loop.Iterations}×";
        var text = $"{count}{Seconds(seconds)}";
        if (loop is null && (block as IConditionable)?.Conditions.Count > 0) text += " exposures, until a condition";
        return string.IsNullOrWhiteSpace(filter) ? text : $"{text} {filter}";
    }

    /// <summary>The exposure time of an instruction that takes one (Take Exposure, Take Subframe Exposure…), else null.</summary>
    private static double? ExposureSeconds(ISequenceItem item) => item switch {
        TakeExposure t  => t.ExposureTime,
        IExposureItem e => e.ExposureTime,
        _               => null,
    };

    private static string Seconds(double seconds) => $"{seconds.ToString("0.##", CultureInfo.InvariantCulture)} s";

    private static IEnumerable<ISequenceItem> Enabled(IEnumerable<ISequenceItem> items) =>
        items.Where(item => item.Status != SequenceEntityStatus.DISABLED);
}
