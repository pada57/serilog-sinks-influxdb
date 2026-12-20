using System.Diagnostics.CodeAnalysis;
using Xunit.Sdk;
using Xunit.v3;

[assembly: ExcludeFromCodeCoverage()]
[assembly: AssemblyFixture(typeof(InfluxDBTestContainer))]
[assembly: Parallelization(Mode = ParallelMode.None)]
