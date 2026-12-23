//
// Copyright (c) 2010-2025 Antmicro
//
// This file is licensed under the MIT License.
// Full license text is available in 'licenses/MIT.txt'.
//
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Peripherals.Wireless;
using Antmicro.Renode.Time;

using NUnit.Framework;

namespace Antmicro.Renode.PeripheralsTests
{
    [TestFixture]
    public class NRF52840_RadioTests
    {
        [SetUp]
        public void SetUp()
        {
            emulation = new Emulation();
            machine = new Machine();
            emulation.AddMachine(machine);
            radio = new NRF52840_Radio(machine);
            machine.SystemBus.Register(radio, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0x1000, 0x1000));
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
        public void ShouldReportCCAIdleAfterEightSymbols()
        {
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x02C, 1); // CCASTART

            emulation.RunFor(TimeInterval.FromMicroseconds(127));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x144));
            emulation.RunFor(TimeInterval.FromMicroseconds(1));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x144));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x148));
        }

        [Test]
        public void ShouldRetainCCAControlModeAndThresholdFields()
        {
            const uint ccaControl = 0x022D2D00;
            radio.WriteDoubleWord(0x66C, ccaControl);

            Assert.AreEqual(ccaControl, radio.ReadDoubleWord(0x66C));
        }

        [Test]
        public void ShouldReportCCABusyWhenFrameIsOnAir()
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x02C, 1); // CCASTART

            radio.ReceiveFrame(new byte[] { 0x00, 0x00 }, null);
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x148));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x144));
        }

        [Test]
        public void ShouldReportCCABusyForFrameReceivedFromWirelessMedium()
        {
            var peerRadio = new NRF52840_Radio(machine);
            machine.SystemBus.Register(peerRadio, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0x2000, 0x1000));

            var medium = new IEEE802_15_4Medium();
            medium.AttachTo(radio);
            medium.AttachTo(peerRadio);
            EmulationManager.Instance.CurrentEmulation = emulation;

            var peerMemory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(peerRadio).Register(peerMemory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            peerMemory.WriteByte(0, 18); // PHR length: 16-byte PSDU + 2-byte FCS
            byte[] psdu =
            {
                0x61, 0x88, 0x07, 0xFE, 0xCA, 0x02, 0x00, 0x01, 0x00,
                (byte)'U', (byte)'I', (byte)'M', (byte)'-', (byte)'R', (byte)'E', (byte)'Q'
            };
            for(var i = 0; i < psdu.Length; ++i)
            {
                peerMemory.WriteByte(i + 1, psdu[i]);
            }

            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x004, 1); // RXEN -> RXIDLE
            peerRadio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            peerRadio.WriteDoubleWord(0x504, 0); // PACKETPTR
            peerRadio.WriteDoubleWord(0x514, (1u << 26) | 8); // CRCINC | LFLEN=8
            peerRadio.WriteDoubleWord(0x518, 0x00000040); // MAXLEN=64
            peerRadio.WriteDoubleWord(0x200, 1u << 1); // END_DISABLE

            var deliveredFrames = 0;
            medium.FrameTransmitted += (_, _, _, frame) =>
            {
                Assert.AreEqual(0x61, frame[2]);
                Assert.AreEqual(0x88, frame[3]);
                ++deliveredFrames;
            };

            for(var trial = 0; trial < 3; ++trial)
            {
                radio.WriteDoubleWord(0x144, 0); // clear CCAIDLE
                radio.WriteDoubleWord(0x148, 0); // clear CCABUSY
                peerRadio.WriteDoubleWord(0x000, 1); // TXEN
                peerRadio.WriteDoubleWord(0x008, 1); // START; WirelessMedium sends a real frame
                radio.WriteDoubleWord(0x02C, 1); // CCASTART during the peer transmission
                emulation.RunFor(TimeInterval.FromMicroseconds(128));

                Assert.AreEqual(1, radio.ReadDoubleWord(0x148), $"CCA trial {trial + 1} should be busy");
                Assert.AreEqual(0, radio.ReadDoubleWord(0x144));

                emulation.RunFor(TimeInterval.FromMicroseconds(700)); // finish RX and peer TX
                radio.WriteDoubleWord(0x148, 0); // clear the previous CCABUSY event
                radio.WriteDoubleWord(0x02C, 1); // CCASTART after the peer stops
                emulation.RunFor(TimeInterval.FromMicroseconds(128));
                Assert.AreEqual(1, radio.ReadDoubleWord(0x144), $"CCA trial {trial + 1} should be idle after TX");
                Assert.AreEqual(0, radio.ReadDoubleWord(0x148));
            }

            Assert.AreEqual(3, deliveredFrames);
        }

        [Test]
        public void ShouldDeliver802154AckFrameOverWirelessMedium()
        {
            var peerRadio = new NRF52840_Radio(machine);
            machine.SystemBus.Register(peerRadio, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0x2000, 0x1000));

            var medium = new IEEE802_15_4Medium();
            medium.AttachTo(radio);
            medium.AttachTo(peerRadio);
            EmulationManager.Instance.CurrentEmulation = emulation;

            var peerMemory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(peerRadio).Register(peerMemory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            peerMemory.WriteByte(0, 5); // ACK PSDU (FCF + sequence + FCS)
            peerMemory.WriteByte(1, 0x02); // ACK frame type
            peerMemory.WriteByte(2, 0x00);
            peerMemory.WriteByte(3, 0x07); // sequence number

            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x008, 1); // START
            peerRadio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            peerRadio.WriteDoubleWord(0x504, 0); // PACKETPTR
            peerRadio.WriteDoubleWord(0x514, (1u << 26) | 8); // CRCINC | LFLEN=8
            peerRadio.WriteDoubleWord(0x518, 0x00000040); // MAXLEN=64

            byte[] deliveredAck = null;
            medium.FrameTransmitted += (_, _, _, frame) => deliveredAck = frame;
            peerRadio.WriteDoubleWord(0x000, 1); // TXEN
            peerRadio.WriteDoubleWord(0x008, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(400));

            Assert.IsNotNull(deliveredAck);
            Assert.AreEqual(5, deliveredAck[1]); // PHR length
            Assert.AreEqual(0x02, deliveredAck[2]);
            Assert.AreEqual(0x00, deliveredAck[3]);
            Assert.AreEqual(0x07, deliveredAck[4]);
            Assert.AreEqual(1, radio.ReadDoubleWord(0x10C)); // receiver END
        }

        [Test]
        public void ShouldReportBusyWhenShortFrameEndsDuringCCAWindow()
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            radio.WriteDoubleWord(0x510, 3); // use short synthetic activity to cover overlap handling
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x02C, 1); // CCASTART
            emulation.RunFor(TimeInterval.FromMicroseconds(64));
            radio.ReceiveFrame(new byte[] { 0x00, 0x00 }, null);
            emulation.RunFor(TimeInterval.FromMicroseconds(64));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x148));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x144));
        }

        [Test]
        public void ShouldApplyCCABusyDisableShortcut()
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x200, (1u << 11) | (1u << 13)); // RXREADY_CCASTART | CCABUSY_DISABLE
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.ReceiveFrame(new byte[] { 0x00, 0x00 }, null);
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x148));
            Assert.AreEqual(1, radio.ReadDoubleWord(0x110));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x550)); // DISABLED
        }

        [Test]
        public void ShouldReportCCAStoppedAndIgnoreScheduledResult()
        {
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x02C, 1); // CCASTART
            radio.WriteDoubleWord(0x030, 1); // CCASTOP
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x14C));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x144));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x148));
        }

        [Test]
        public void ShouldRaisePHYENDAndInterruptAt802154Airtime()
        {
            ConfigureTx(mode: 15);
            radio.WriteDoubleWord(0x304, 1u << 27); // PHYEND interrupt
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START

            // PHR + two-byte PSDU + two-byte FCS + preamble/SFD = 10 bytes.
            emulation.RunFor(TimeInterval.FromMicroseconds(319));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x16C));
            emulation.RunFor(TimeInterval.FromMicroseconds(1));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x16C));
            Assert.IsTrue(radio.IRQ.IsSet);
        }

        [Test]
        public void ShouldApplyPHYENDStartShortcutWithoutSendingTwice()
        {
            ConfigureTx(mode: 15);
            var sentFrames = 0;
            radio.FrameSent += (_, _) => ++sentFrames;
            radio.WriteDoubleWord(0x200, 1u << 21); // PHYEND_START
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(320));

            Assert.AreEqual(2, sentFrames);
            Assert.AreEqual(1, radio.ReadDoubleWord(0x16C));
        }

        [Test]
        public void ShouldApplyPHYENDDisableShortcut()
        {
            ConfigureTx(mode: 15);
            radio.WriteDoubleWord(0x200, 1u << 20); // PHYEND_DISABLE
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(320));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x16C));
            Assert.AreEqual(1, radio.ReadDoubleWord(0x110));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x550)); // DISABLED
        }

        [Test]
        public void ShouldApplyCCAIdleTxEnableShortcut()
        {
            ConfigureTx(mode: 15);
            radio.WriteDoubleWord(0x200, (1u << 11) | (1u << 12)); // RXREADY_CCASTART | CCAIDLE_TXEN
            radio.WriteDoubleWord(0x004, 1); // RXEN
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x144));
            Assert.AreEqual(1, radio.ReadDoubleWord(0x154)); // TXREADY
            Assert.AreEqual(10, radio.ReadDoubleWord(0x550)); // TXIDLE
        }

        [Test]
        public void ShouldApplyCCAIdleStopShortcut()
        {
            radio.WriteDoubleWord(0x200, (1u << 11) | (1u << 17)); // RXREADY_CCASTART | CCAIDLE_STOP
            radio.WriteDoubleWord(0x004, 1); // RXEN
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x144)); // CCAIDLE
            Assert.AreEqual(2, radio.ReadDoubleWord(0x550)); // RXIDLE after STOP
        }

        [Test]
        public void ShouldStopReceiveAndCancelItsScheduledEnd()
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.ReceiveFrame(new byte[] { 0x00, 0x00 }, null);
            radio.WriteDoubleWord(0x00C, 1); // STOP
            emulation.RunFor(TimeInterval.FromMicroseconds(400));

            Assert.AreEqual(0, radio.ReadDoubleWord(0x10C));
            Assert.AreEqual(2, radio.ReadDoubleWord(0x550)); // RXIDLE
        }

        [Test]
        public void ShouldApplyEndStartShortcutForConsecutivePackets()
        {
            ConfigureTx(mode: 15);
            var sentFrames = 0;
            radio.FrameSent += (_, _) => ++sentFrames;
            radio.WriteDoubleWord(0x200, 1u << 5); // END_START
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(321));

            Assert.AreEqual(2, sentFrames);
        }

        [Test]
        public void ShouldCancelPacketEventsWhenDisabledBeforeCompletion()
        {
            ConfigureTx(mode: 15);
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            radio.WriteDoubleWord(0x010, 1); // DISABLE
            emulation.RunFor(TimeInterval.FromMicroseconds(400));

            Assert.AreEqual(0, radio.ReadDoubleWord(0x10C));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x16C));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x550));
        }

        [Test]
        public void ShouldCancelPacketEventsWhenStoppedDuringTransmission()
        {
            ConfigureTx(mode: 15);
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            radio.WriteDoubleWord(0x00C, 1); // STOP
            emulation.RunFor(TimeInterval.FromMicroseconds(400));

            Assert.AreEqual(0, radio.ReadDoubleWord(0x10C));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x16C));
            Assert.AreEqual(10, radio.ReadDoubleWord(0x550)); // TXIDLE
        }

        [Test]
        public void ShouldNotCompleteCCAAfterRadioIsDisabled()
        {
            radio.WriteDoubleWord(0x004, 1); // RXEN
            radio.WriteDoubleWord(0x02C, 1); // CCASTART
            radio.WriteDoubleWord(0x010, 1); // DISABLE
            emulation.RunFor(TimeInterval.FromMicroseconds(128));

            Assert.AreEqual(0, radio.ReadDoubleWord(0x144));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x148));
            Assert.AreEqual(1, radio.ReadDoubleWord(0x110));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x550)); // Disabled
        }

        [Test]
        public void ShouldKeepLegacyOneMegabitTiming()
        {
            ConfigureTx(mode: 3);
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START

            // Existing non-802.15.4 timing remains (header + payload + legacy CRC model).
            emulation.RunFor(TimeInterval.FromMicroseconds(55));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x10C));
            emulation.RunFor(TimeInterval.FromMicroseconds(1));
            Assert.AreEqual(1, radio.ReadDoubleWord(0x10C));
        }

        [Test]
        public void ShouldUseIEEE802154LengthIncludingFCSForAirtimeAndRAM()
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            memory.WriteByte(0, 18); // 16-byte MAC PSDU + 2-byte FCS in the PHR length
            for(var i = 0; i < 16; ++i)
            {
                memory.WriteByte((long)(i + 1), (byte)(0xA0 + i));
            }
            radio.WriteDoubleWord(0x510, 15); // IEEE 802.15.4
            radio.WriteDoubleWord(0x504, 0); // PACKETPTR
            radio.WriteDoubleWord(0x514, (1u << 26) | 8); // CRCINC | LFLEN=8
            radio.WriteDoubleWord(0x518, 0x00000040); // MAXLEN=64
            byte[] sentFrame = null;
            radio.FrameSent += (_, frame) => sentFrame = frame;
            radio.WriteDoubleWord(0x000, 1); // TXEN
            radio.WriteDoubleWord(0x008, 1); // START
            emulation.RunFor(TimeInterval.FromMicroseconds(767));
            Assert.AreEqual(0, radio.ReadDoubleWord(0x10C));
            emulation.RunFor(TimeInterval.FromMicroseconds(1));

            Assert.AreEqual(1, radio.ReadDoubleWord(0x10C));
            Assert.IsNotNull(sentFrame);
            Assert.AreEqual(18, sentFrame[1]);
            Assert.AreEqual(0xA0, sentFrame[2]);
            Assert.AreEqual(0xAF, sentFrame[17]);
        }

        private void ConfigureTx(uint mode)
        {
            var memory = new MappedMemory(machine, 0x100);
            machine.GetSystemBus(radio).Register(memory, new Antmicro.Renode.Peripherals.Bus.BusRangeRegistration(0, 0x100));
            memory.WriteByte(0, 2); // one-byte PHR length field
            memory.WriteByte(1, 0xAA);
            memory.WriteByte(2, 0xBB);
            radio.WriteDoubleWord(0x510, mode); // MODE
            radio.WriteDoubleWord(0x504, 0); // PACKETPTR
            radio.WriteDoubleWord(0x514, 8); // LFLEN=8
            radio.WriteDoubleWord(0x518, 0x00000040); // MAXLEN=64
        }

        private Emulation emulation;
        private Machine machine;
        private NRF52840_Radio radio;
    }
}
