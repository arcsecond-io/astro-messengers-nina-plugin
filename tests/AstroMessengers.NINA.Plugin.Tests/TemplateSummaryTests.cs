using AstroMessengers.NINA.Plugin.Sequencer;
using FluentAssertions;
using Moq;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Profile.Interfaces;
using NINA.Sequencer.Conditions;
using NINA.Sequencer.Container;
using NINA.Sequencer.SequenceItem.Imaging;
using NINA.Sequencer.SequenceItem.Utility;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using NUnit.Framework;

namespace AstroMessengers.NINA.Plugin.Tests;

public class TemplateSummaryTests {
    // Take Exposure reads the profile in its constructor: recursive mocks answer for every service.
    private static T Service<T>() where T : class => new Mock<T> { DefaultValue = DefaultValue.Mock }.Object;

    private static TakeExposure Exposure(double seconds) =>
        new(Service<IProfileService>(), Service<ICameraMediator>(), Service<IImagingMediator>(),
            Service<IImageSaveMediator>(), Service<IImageHistoryVM>()) { ExposureTime = seconds };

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
