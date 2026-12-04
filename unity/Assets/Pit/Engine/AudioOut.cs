// Where the sound goes out. Unity asks for samples from its own audio thread, a few hundred at a
// time; every one of them comes from the game's synthesiser. There are no audio files.

using Pit.Audio;
using UnityEngine;

namespace Pit.Engine
{
    /// <summary>Sits beside the listener, where what it writes is what is heard.</summary>
    public sealed class AudioOut : MonoBehaviour
    {
        /// <summary>Set once, before any sound is wanted. (Read from the audio thread.)</summary>
        public volatile Sfx Sfx;
        private int sampleRate = 48000;

        /// <summary>
        /// Ask for sound to leave soon after it is made: the default waits long enough that a shot is
        /// heard after it is seen. Call before anything else touches audio.
        /// </summary>
        public static int Configure()
        {
            AudioConfiguration c = AudioSettings.GetConfiguration();
            // (Windows drivers vary more: a little more room there.)
            int want = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor ? 512 : 256;
            if (c.dspBufferSize != want)
            {
                c.dspBufferSize = want;
                AudioSettings.Reset(c);
            }
            return AudioSettings.outputSampleRate;
        }

        private void Awake()
        {
            sampleRate = AudioSettings.outputSampleRate;
            AudioSettings.OnAudioConfigurationChanged += OnConfigurationChanged;
        }

        private void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnConfigurationChanged;
        }

        private void OnConfigurationChanged(bool deviceWasChanged)
        {
            sampleRate = AudioSettings.outputSampleRate;
        }

        // (Unity's audio thread.)
        private void OnAudioFilterRead(float[] data, int channels)
        {
            Sfx sfx = Sfx;
            if (sfx != null) sfx.Render(data, channels, sampleRate);
        }
    }
}
