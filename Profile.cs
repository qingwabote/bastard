using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bastard
{
    public struct Entry
    {
        public FixedString32Bytes Name;
        public float Avg;
        public float Max;
    }

    public struct Profile
    {
        public readonly struct Handle
        {
            public readonly ref struct Scope
            {
                private readonly Handle m_Hanlde;

                internal Scope(Handle hanlde)
                {
                    m_Hanlde = hanlde;
                    m_Hanlde.Begin();
                }

                public void Dispose()
                {
                    m_Hanlde.End();
                }
            }

            public readonly int Entry;

            internal Handle(int entry)
            {
                Entry = entry;
            }

            public Scope Auto()
            {
                return new(this);
            }

            public void Begin()
            {
                Profile.Begin(Entry);
            }

            public void End()
            {
                Profile.End(Entry);
            }

            public void Delta(float value)
            {
                Profile.Delta(Entry, value);
            }
        }

        public static float FPS { get; private set; }

        private struct Timer
        {
            public double Now;
            public float Sum;
            public float Max;
        }

        private struct State
        {
            public FixedList512Bytes<Entry> Entries;
            public FixedList512Bytes<Timer> Timers;
            public bool Running;
        }
        private class StateTag { }
        private static readonly SharedStatic<State> s_State = SharedStatic<State>.GetOrCreate<StateTag>();

        public static ref readonly FixedList512Bytes<Entry> Entries => ref s_State.Data.Entries;

        private static readonly Handle s_Render = new(0);

        static Profile()
        {
            Initialize();
        }

        /// <summary>
        /// Use BurstDiscard to escape the duplicated invocation from burst
        /// </summary>
        [BurstDiscard]
        private static void Initialize()
        {
            s_State.Data.Entries = new() { new Entry() { Name = "Render" } };
            s_State.Data.Timers = new() { default };
        }

        public static void Run()
        {
            if (s_State.Data.Running)
            {
                return;
            }

            float elapse = 0;
            int frames = 0;

            RenderPipelineManager.beginContextRendering += (context, cameras) =>
            {
                s_Render.Begin();
            };
            RenderPipelineManager.endContextRendering += (context, cameras) =>
            {
                s_Render.End();

                frames += 1;
                elapse += Time.unscaledDeltaTime;

                if (elapse < 1.0f)
                {
                    return;
                }

                FPS = math.round(frames / elapse);

                ref var state = ref s_State.Data;
                for (int i = 0; i < state.Entries.Length; i++)
                {
                    ref var timer = ref state.Timers.ElementAt(i);
                    ref var entry = ref state.Entries.ElementAt(i);
                    entry.Avg = timer.Sum / frames;
                    entry.Max = timer.Max;
                    timer = default;
                }

                frames = 0;
                elapse = 0;
            };

            Reset();

            s_State.Data.Running = true;
        }

        /// <summary>
        /// Give up burst compatibility. This function may be invoked by static initialization in burst, its side effects will not persist across play mode sessions.
        /// There is no reliable way to report an error in burst static initialization, so I take a step back and disable all invocations in burst.
        /// </summary>
        [BurstDiscard]
        public static Handle DefineEntry(FixedString32Bytes name)
        {
            ref var state = ref s_State.Data;

            state.Entries.Add(new Entry()
            {
                Name = name
            });
            state.Timers.Add(default);

            return new(state.Entries.Length - 1);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern double emscripten_get_now();

        private static void Begin(int entry)
        {
            ref var state = ref s_State.Data;

            state.Timers.ElementAt(entry).Now = emscripten_get_now();
        }

        private static void End(int entry)
        {
            ref var state = ref s_State.Data;

            Delta(entry, (float)(emscripten_get_now() - state.Timers.ElementAt(entry).Now));
        }
#else
        private static void Begin(int entry)
        {
            ref var state = ref s_State.Data;

            if (!state.Running)
            {
                return;
            }

            JobHandle.ScheduleBatchedJobs();
            state.Timers.ElementAt(entry).Now = Time.realtimeSinceStartupAsDouble;
        }

        private static void End(int entry)
        {
            ref var state = ref s_State.Data;

            if (!state.Running)
            {
                return;
            }

            JobHandle.ScheduleBatchedJobs();
            Delta(entry, (float)(Time.realtimeSinceStartupAsDouble - state.Timers.ElementAt(entry).Now) * 1000);
        }
#endif

        private static void Delta(int entry, float value)
        {
            ref var state = ref s_State.Data;

            if (!state.Running)
            {
                return;
            }

            ref var timer = ref state.Timers.ElementAt(entry);
            timer.Sum += value;
            timer.Max = math.max(value, timer.Max);
        }

        public static void Reset()
        {
            s_State.Data.Timers = new()
            {
                Length = s_State.Data.Timers.Length
            };
        }
    }
}
