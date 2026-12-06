using NUnit.Framework;

namespace VZC.Sim.Tests
{
    /// <summary>S0 smoke: proves NUnit EditMode discovery works on the VZC.Sim.Tests asmdef.</summary>
    public class SmokeTests
    {
        [Test]
        public void Test_runner_exercises_the_Sim_tests_assembly()
        {
            Assert.That(true, Is.True);
        }
    }
}
