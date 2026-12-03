using AstroMessengers.NINA.Plugin.Sequencer;
using FluentAssertions;
using NINA.Sequencer.Conditions;
using NINA.Sequencer.Container;
using NINA.Sequencer.SequenceItem.Imaging;
using NINA.Sequencer.SequenceItem.Utility;
using NUnit.Framework;

namespace AstroMessengers.NINA.Plugin.Tests;

public class TemplateSummaryTests {
    private static TakeExposure Exposure(double seconds) =>
        new(null!, null!, null!, null!, null!) { ExposureTime = seconds };

    [Test]
    public void An_empty_target_container_takes_no_exposure() {
        var empty = new SequentialContainer();
        TemplateSummary.TakesExposures(empty).Should().BeFalse();
        TemplateSummary.Describe(empty).Should().BeEmpty();
    }

    [Test]
    public void A_looped_block_reads_as_count_times_seconds_and_annotations_are_left_out() {
        var block = new SequentialContainer();
        block.Add(Exposure(300));
        block.Add(new LoopCondition { Iterations = 20 });
        var template = new SequentialContainer();
        template.Add(new Annotation());
        template.Add(block);

        TemplateSummary.TakesExposures(template).Should().BeTrue();
        TemplateSummary.Describe(template).Should().Be("20×300 s");
    }

    [Test]
    public void A_single_exposure_reads_as_one() {
        var template = new SequentialContainer();
        var nested = new SequentialContainer();
        template.Add(nested);
        nested.Add(new SequentialContainer());
        template.Add(Exposure(60));
        TemplateSummary.Describe(template).Should().Be("1×60 s");
    }
}
