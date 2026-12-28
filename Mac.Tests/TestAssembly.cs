using Xunit;

// UiText.Language is process-wide: tests that read or switch it must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
