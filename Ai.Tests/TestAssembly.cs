using Xunit;

// The fake-provider tests bind loopback ports and read process-wide state: run test classes one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
