using Corex64;
using System;

namespace mml2vgmIDEx64
{
    /// <summary>
    /// Playback driver for the SiON engine. Unlike the register-writing
    /// drivers, SiON produces PCM itself; the audio callback asks this
    /// driver for a block and the SoundManager only supplies the tick.
    /// </summary>
    public class sion : baseDriver
    {
        public SionEngine engine = null;

        public override bool init(
            outDatum[] vgmBuf,
            ChipRegister chipRegister,
            EnmChip[] useChip,
            uint latency,
            uint waitTime,
            long jumpPointClock)
        {
            this.vgmBuf = vgmBuf;
            this.chipRegister = chipRegister;
            this.useChip = useChip ?? new EnmChip[] { EnmChip.Unuse };
            this.latency = latency;
            this.waitTime = waitTime;
            this.jumpPointClock = jumpPointClock;

            Counter = 0;
            TotalCounter = 0;
            LoopCounter = 0;
            vgmFrameCounter = 0;
            Stopped = false;
            return true;
        }

        /// <summary>
        /// Called once per sample tick by the SoundManager. Must stay cheap:
        /// all engine polling happens in <see cref="Render"/>.
        /// </summary>
        public override void oneFrameProc()
        {
            if (engine == null) return;
            Counter++;
            TotalCounter++;
        }

        public override GD3 getGD3Info(byte[] buf, uint vgmGd3)
        {
            return new GD3();
        }

        public void Render(short[] buffer, int offset, int sampleCount)
        {
            if (engine == null)
            {
                for (int i = 0; i < sampleCount; i++) buffer[offset + i] = 0;
                return;
            }

            bool playing;
            int repeatCount;
            engine.Render(buffer, offset, sampleCount, out playing, out repeatCount);
            LoopCounter = repeatCount;
            if (!playing) Stopped = true;
        }

        public float[] RenderFloat(int frames, out bool playing, out int repeatCount)
        {
            if (engine == null)
            {
                playing = false;
                repeatCount = 0;
                return new float[frames * 2];
            }

            float[] block = engine.RenderFloatBlock(frames, out playing, out repeatCount);
            LoopCounter = repeatCount;
            return block;
        }
    }
}
