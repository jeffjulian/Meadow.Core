using System;
using System.Collections.Generic;

namespace ArduinoVentunoQFireworksMatrix;

/// <summary>
/// Builds a deterministic 3-bit grayscale fireworks finale for the 8 x 13 VENTUNO Q LED matrix.
/// The animation is rendered into 104-byte frames and sent only through the Bridge companion.
/// </summary>
internal static class FireworksFinale
{
    public const int MatrixRows = 8;
    public const int MatrixColumns = 13;
    public const int FramePixelCount = MatrixRows * MatrixColumns;
    public const int GrayscaleBits = 3;
    public const int MaxGrayLevel = (1 << GrayscaleBits) - 1;

    private const double GlowDecay = 0.52;
    private const double ParticleDrag = 0.88;
    private const double BottomRow = 7.15;
    private const int TailFrames = 16;

    public static byte[][] BuildFrames()
    {
        var plans = CreateShellPlans();
        var totalFrames = 0;
        foreach (var plan in plans)
        {
            var endFrame = plan.LaunchFrame + plan.FlightFrames + plan.LifetimeFrames;
            if (endFrame > totalFrames)
            {
                totalFrames = endFrame;
            }
        }

        totalFrames += TailFrames;

        var glow = new double[FramePixelCount];
        var shells = new List<ShellState>(plans.Count);
        foreach (var plan in plans)
        {
            shells.Add(new ShellState(plan));
        }

        var particles = new List<Particle>();
        var frames = new byte[totalFrames][];

        for (var frameIndex = 0; frameIndex < totalFrames; frameIndex++)
        {
            DecayGlow(glow);
            UpdateShells(frameIndex, shells, particles, glow);
            UpdateParticles(particles, glow);
            frames[frameIndex] = RenderFrame(glow);
        }

        return frames;
    }

    private static IReadOnlyList<ShellPlan> CreateShellPlans()
    {
        // Every shell launches from inside the panel. Bursts are intentionally allowed to
        // expand past the top and side edges so they read as full-size fireworks on 13 x 8.
        // Each plan is (launch frame, launch column, burst column, burst row, flight frames,
        // kind, particle count, speed, lifetime, gravity, phase, seed).
        return new[]
        {
            // Solo shells: ring, peony, and a heavier drooping willow.
            new ShellPlan(0, 3.8, 4.0, 2.8, 15, BurstKind.Ring, 10, 0.80, 22, 0.010, 0.25, 101),
            new ShellPlan(40, 9.0, 9.0, 2.6, 15, BurstKind.Peony, 12, 0.95, 24, 0.016, 1.05, 202),
            new ShellPlan(82, 6.2, 6.5, 2.2, 17, BurstKind.Willow, 10, 0.80, 30, 0.040, 0.70, 303),
            new ShellPlan(134, 1.8, 2.5, 2.8, 15, BurstKind.Ring, 10, 0.85, 20, 0.010, 0.15, 404),
            new ShellPlan(174, 10.8, 10.3, 2.8, 15, BurstKind.Peony, 12, 1.00, 24, 0.016, 0.90, 505),

            // Finale: a left/right pair, followed by a brighter central hero burst. Sparks
            // are allowed to clip off the edges instead of being compressed to fit.
            new ShellPlan(220, 3.0, 3.0, 2.8, 15, BurstKind.Peony, 12, 1.05, 22, 0.018, 0.30, 606),
            new ShellPlan(223, 10.0, 10.0, 2.8, 15, BurstKind.Peony, 12, 1.05, 22, 0.018, 0.90, 707),
            new ShellPlan(246, 6.5, 6.5, 2.4, 15, BurstKind.Ring, 12, 1.00, 28, 0.012, 0.50, 808)
        };
    }

    private static void DecayGlow(double[] glow)
    {
        for (var i = 0; i < glow.Length; i++)
        {
            var decayed = glow[i] * GlowDecay;
            glow[i] = decayed < 0.25 ? 0.0 : decayed;
        }
    }

    private static void UpdateShells(
        int frameIndex,
        List<ShellState> shells,
        List<Particle> particles,
        double[] glow)
    {
        foreach (var shell in shells)
        {
            var plan = shell.Plan;
            if (frameIndex < plan.LaunchFrame)
            {
                continue;
            }

            if (!shell.Started)
            {
                shell.Started = true;
                AddGlow(glow, plan.LaunchColumn, 7.0, 5.0);
            }

            if (shell.Exploded)
            {
                continue;
            }

            var age = frameIndex - plan.LaunchFrame;
            if (age >= plan.FlightFrames)
            {
                shell.Exploded = true;
                SpawnBurst(plan, particles, glow);
                continue;
            }

            var progress = age / (double)plan.FlightFrames;
            var x = plan.LaunchColumn + ((plan.BurstColumn - plan.LaunchColumn) * progress);
            var y = BottomRow + ((plan.BurstRow - BottomRow) * progress);
            AddGlow(glow, x, y, MaxGrayLevel);
        }
    }

    private static void SpawnBurst(ShellPlan plan, List<Particle> particles, double[] glow)
    {
        var random = new Random(plan.Seed);
        for (var i = 0; i < plan.ParticleCount; i++)
        {
            var angle = plan.Phase + (Math.Tau * i / plan.ParticleCount);
            double speedFactor;
            switch (plan.Kind)
            {
                case BurstKind.Ring:
                    speedFactor = 1.0;
                    break;
                case BurstKind.Willow:
                    speedFactor = 0.45 + (0.55 * random.NextDouble());
                    angle += (random.NextDouble() - 0.5) * 0.22;
                    break;
                default:
                    speedFactor = 0.65 + (0.55 * random.NextDouble());
                    angle += (random.NextDouble() - 0.5) * 0.28;
                    break;
            }

            var speed = plan.Speed * speedFactor;
            particles.Add(new Particle
            {
                X = plan.BurstColumn,
                Y = plan.BurstRow,
                Vx = Math.Cos(angle) * speed,
                Vy = Math.Sin(angle) * speed * 0.84,
                Gravity = plan.Gravity,
                Life = plan.LifetimeFrames,
                MaxLife = plan.LifetimeFrames,
                Flicker = plan.Kind != BurstKind.Ring && random.NextDouble() < 0.22,
                FlickerPhase = random.Next(4)
            });
        }

        // Bright impact flash and its nearest neighbors make the explosion read clearly on the tiny display.
        AddGlow(glow, plan.BurstColumn, plan.BurstRow, MaxGrayLevel);
        AddGlow(glow, plan.BurstColumn - 0.8, plan.BurstRow, 4.0);
        AddGlow(glow, plan.BurstColumn + 0.8, plan.BurstRow, 4.0);
        AddGlow(glow, plan.BurstColumn, plan.BurstRow - 0.8, 4.0);
        AddGlow(glow, plan.BurstColumn, plan.BurstRow + 0.8, 4.0);
    }

    private static void UpdateParticles(List<Particle> particles, double[] glow)
    {
        for (var i = particles.Count - 1; i >= 0; i--)
        {
            var particle = particles[i];
            particle.Life--;
            if (particle.Life <= 0)
            {
                particles.RemoveAt(i);
                continue;
            }

            particle.Vx *= ParticleDrag;
            particle.Vy = (particle.Vy * ParticleDrag) + particle.Gravity;
            particle.X += particle.Vx;
            particle.Y += particle.Vy;

            if (particle.X < -0.5 || particle.X > MatrixColumns - 0.5 ||
                particle.Y < -0.5 || particle.Y > MatrixRows - 0.5)
            {
                continue;
            }

            if (particle.Flicker && ((particle.Life + particle.FlickerPhase) % 5 == 0))
            {
                continue;
            }

            var normalizedLife = particle.Life / (double)particle.MaxLife;
            var brightness = 1.0 + ((MaxGrayLevel - 1) * Math.Pow(normalizedLife, 1.4));
            AddGlow(glow, particle.X, particle.Y, brightness);
        }
    }

    private static void AddGlow(double[] glow, double x, double y, double level)
    {
        var column = (int)Math.Round(x, MidpointRounding.AwayFromZero);
        var row = (int)Math.Round(y, MidpointRounding.AwayFromZero);
        if (column < 0 || column >= MatrixColumns || row < 0 || row >= MatrixRows)
        {
            return;
        }

        var index = (row * MatrixColumns) + column;
        var clamped = Math.Min(MaxGrayLevel, level);
        if (clamped > glow[index])
        {
            glow[index] = clamped;
        }
    }

    private static byte[] RenderFrame(double[] glow)
    {
        var frame = new byte[FramePixelCount];
        for (var i = 0; i < glow.Length; i++)
        {
            var level = (int)Math.Round(glow[i], MidpointRounding.AwayFromZero);
            frame[i] = (byte)Math.Clamp(level, 0, MaxGrayLevel);
        }

        return frame;
    }

    private enum BurstKind
    {
        Ring,
        Peony,
        Willow
    }

    private readonly record struct ShellPlan(
        int LaunchFrame,
        double LaunchColumn,
        double BurstColumn,
        double BurstRow,
        int FlightFrames,
        BurstKind Kind,
        int ParticleCount,
        double Speed,
        int LifetimeFrames,
        double Gravity,
        double Phase,
        int Seed);

    private sealed class ShellState
    {
        public ShellState(ShellPlan plan)
        {
            Plan = plan;
        }

        public ShellPlan Plan { get; }

        public bool Started { get; set; }

        public bool Exploded { get; set; }
    }

    private sealed class Particle
    {
        public double X { get; set; }

        public double Y { get; set; }

        public double Vx { get; set; }

        public double Vy { get; set; }

        public double Gravity { get; set; }

        public int Life { get; set; }

        public int MaxLife { get; set; }

        public bool Flicker { get; set; }

        public int FlickerPhase { get; set; }
    }
}
