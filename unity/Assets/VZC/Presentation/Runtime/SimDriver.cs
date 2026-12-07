// §4.1 tick driver: runs the deterministic sim at its fixed 10 Hz inside the
// engine frame loop. Rendering reads State only — never the reverse (§11.5).

using System.Collections.Generic;
using UnityEngine;
using VZC.Sim;
using static VZC.Sim.Sim; // type-vs-namespace: Sim.Sim resolves through using static

namespace VZC.Presentation
{
    public sealed class SimDriver : MonoBehaviour
    {
        public MatchState State;
        public bool Paused;
        public double TickInterval = 0.1; // §11.1: 100 ms

        private double accumulator;
        private readonly List<Command> inbox = new List<Command>();

        public void NewMatch(uint[] seed, string difficulty = "medium")
        {
            State = CreateMatch(seed, difficulty);
            accumulator = 0;
        }

        /// <summary>Queue a player command — applied at the next tick, in submit order.</summary>
        public void Submit(Command cmd)
        {
            inbox.Add(cmd);
        }

        private void Update()
        {
            if (State == null || Paused) return;
            accumulator += Time.deltaTime;
            var steps = 0;
            while (accumulator >= TickInterval && steps < 20) // catch-up cap keeps the loop responsive
            {
                accumulator -= TickInterval;
                Step(State, new List<Command>(inbox)); // the tick pipeline, §4.1
                inbox.Clear();
                steps++;
            }
        }
    }
}
