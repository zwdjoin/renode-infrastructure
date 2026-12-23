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
        public void ShouldStopCounterOnShutdown()
        {
            timer.WriteDoubleWord(0x504, 0); // TIMER mode
            timer.WriteDoubleWord(0x510, 4); // 1 MHz
            timer.WriteDoubleWord(0x000, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(10));

            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            var beforeShutdown = timer.ReadDoubleWord(0x54C);
            Assert.Greater(beforeShutdown, 0);

            timer.WriteDoubleWord(0x010, 1); // SHUTDOWN
            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.AreEqual(0, timer.ReadDoubleWord(0x54C));
            emulation.RunFor(TimeInterval.FromMicroseconds(100));
            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.AreEqual(0, timer.ReadDoubleWord(0x54C));

            timer.WriteDoubleWord(0x000, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(5));
            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.Greater(timer.ReadDoubleWord(0x54C), 0);
        }

        [Test]
        public void ShouldStopCounterOnCompareStopShortcut()
        {
            timer.WriteDoubleWord(0x504, 0); // TIMER mode
            timer.WriteDoubleWord(0x510, 4); // 1 MHz
            timer.WriteDoubleWord(0x540, 3); // CC0 = 3 us
            timer.WriteDoubleWord(0x200, 1u << 8); // COMPARE0_STOP
            timer.WriteDoubleWord(0x000, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(10));

            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.AreEqual(3, timer.ReadDoubleWord(0x54C));
        }

        [Test]
        public void ShouldStopCounterModeOnCompareStopShortcut()
        {
            timer.WriteDoubleWord(0x504, 1); // COUNTER mode
            timer.WriteDoubleWord(0x540, 2); // CC0 = second count
            timer.WriteDoubleWord(0x200, 1u << 8); // COMPARE0_STOP
            timer.WriteDoubleWord(0x000, 1); // START
            timer.WriteDoubleWord(0x008, 1); // COUNT (1)
            timer.WriteDoubleWord(0x008, 1); // COUNT (2), compare stops timer
            timer.WriteDoubleWord(0x008, 1); // COUNT after stop is ignored

            timer.WriteDoubleWord(0x04C, 1); // CAPTURE3
            Assert.AreEqual(2, timer.ReadDoubleWord(0x54C));
        }

        private Emulation emulation;
        private Machine machine;
        private NRF52840_Timer timer;
    }
}
