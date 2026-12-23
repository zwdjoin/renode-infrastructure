//
// Copyright (c) 2010-2025 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

using NUnit.Framework;

namespace Antmicro.Renode.PeripheralsTests
{
    [TestFixture]
    public class NRF52840_TimerTests
    {
        [SetUp]
        public void SetUp()
        {
            emulation = new Emulation();
            machine = new Machine();
            emulation.AddMachine(machine);
            timer = new NRF52840_Timer(machine, 6);
            machine.SystemBus.Register(timer, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0x4000, 0x1000));
        }

        [TearDown]
        public void TearDown()
        {
            if(ReferenceEquals(EmulationManager.Instance.CurrentEmulation, emulation))
            {
                EmulationManager.Instance.CurrentEmulation = new Emulation();
            }
            else
            {
                emulation.Dispose();
            }
        }

        [Test]
        public void ShouldStopCounterOnShutdownAndResumeOnStart()
        {
            timer.WriteDoubleWord(0x504, 0); // TIMER mode
            timer.WriteDoubleWord(0x510, 4); // 1 MHz
            timer.WriteDoubleWord(0x000, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(10));

            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            var beforeShutdown = timer.ReadDoubleWord(0x54C);
            Assert.Greater(beforeShutdown, 0);

            timer.WriteDoubleWord(0x010, 1); // SHUTDOWN
            emulation.RunFor(TimeInterval.FromMicroseconds(100));
            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.AreEqual(beforeShutdown, timer.ReadDoubleWord(0x54C));

            timer.WriteDoubleWord(0x000, 1); // START resumes the retained counter
            emulation.RunFor(TimeInterval.FromMicroseconds(10));
            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.Greater(timer.ReadDoubleWord(0x54C), beforeShutdown);
        }

        private Emulation emulation;
        private Machine machine;
        private NRF52840_Timer timer;
    }
}
