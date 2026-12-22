using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Demos
{
    public enum CyberRushDifficulty
    {
        Normal,
        Insane,
    }

    public enum CyberRushTargetKind
    {
        Drone,
        Armored,
        Explosive,
        Boss,
    }

    public enum CyberRushOutcome
    {
        Playing,
        Victory,
        Defeat,
    }

    // Qadronix Cyber Rush XR's rules, apart from anything on screen: target kinds, waves, bosses,
    // scoring, the combo multiplier (x2, x4, x8), the Overdrive meter and its slow-mo, chain
    // reactions and the per-difficulty best score keys.
    public static class CyberRushRules
    {
        public const int FinalWave = 10;
        // Targets start on a dome this far from the player and fly straight in.
        public const float SpawnDistance = 5.5f;
        public const float ReachDistance = 0.7f;
        // Looking at one target this long fires at it; a short lockout keeps the gaze from double-firing.
        public const float DwellSeconds = 0.28f;
        public const float FireLockoutSeconds = 0.07f;
        // A short pause between clearing a wave and the next one arriving.
        public const float WaveBreakSeconds = 1.6f;
        // Overdrive: fills with hits, then can be triggered for slow-mo and double points.
        public const float OverdriveMax = 100f;
        public const float OverdriveSeconds = 8f;
        public const float OverdriveTimeScale = 0.45f;
        public const int OverdriveScoreMultiplier = 2;
        public const float OverdriveDecayPerSecond = 4f;
        // A light hitstop on strong hits; a hitstop wins over the Overdrive slow-mo.
        public const float HitstopSeconds = 0.035f;
        public const float HitstopTimeScale = 0.08f;
        // Chain reaction: an exploding target damages every other target this close to it.
        public const float ChainRadius = 1.3f;
        public const int ChainDamage = 1;
        public const string BestKeyNormal = "CyberRushBest.Normal";
        public const string BestKeyInsane = "CyberRushBest.Insane";

        public static bool IsInsane(CyberRushDifficulty difficulty) => difficulty == CyberRushDifficulty.Insane;

        public static string BestKey(CyberRushDifficulty difficulty) => IsInsane(difficulty) ? BestKeyInsane : BestKeyNormal;

        public static int MaxHealth(CyberRushDifficulty difficulty) => IsInsane(difficulty) ? 75 : 100;

        // Combo multiplier: x2 from a combo of 4, x4 from 10, x8 from 20.
        public static int Multiplier(int combo) => combo >= 20 ? 8 : combo >= 10 ? 4 : combo >= 4 ? 2 : 1;

        public static int BasePoints(CyberRushTargetKind kind)
        {
            switch (kind)
            {
                case CyberRushTargetKind.Drone: return 100;
                case CyberRushTargetKind.Armored: return 200;
                case CyberRushTargetKind.Explosive: return 150;
                case CyberRushTargetKind.Boss: return 1000;
                default: return 0;
            }
        }

        public static int TargetHealth(CyberRushTargetKind kind, int wave, CyberRushDifficulty difficulty)
        {
            switch (kind)
            {
                case CyberRushTargetKind.Drone: return 1;
                case CyberRushTargetKind.Explosive: return 1;
                case CyberRushTargetKind.Armored: return IsInsane(difficulty) ? 4 : 3;
                case CyberRushTargetKind.Boss: return BossHealth(wave, difficulty);
                default: return 1;
            }
        }

        public static int BossHealth(int wave, CyberRushDifficulty difficulty)
        {
            var tier = Mathf.Max(1, wave);
            return (IsInsane(difficulty) ? 12 : 9) + tier * (IsInsane(difficulty) ? 3 : 2);
        }

        // Boss waves: every third wave in Insane, every fourth in Normal, and always the final wave.
        public static bool IsBossWave(int wave, CyberRushDifficulty difficulty)
        {
            if (wave < 1)
                return false;
            if (wave >= FinalWave)
                return true;
            return IsInsane(difficulty) ? wave % 3 == 0 : wave % 4 == 0;
        }

        // Targets in a wave, before the boss (which comes last, on a boss wave).
        public static int TargetsInWave(int wave, CyberRushDifficulty difficulty)
        {
            var w = Mathf.Max(1, wave);
            return IsInsane(difficulty) ? 6 + w * 3 : 5 + w * 2;
        }

        // The kind of the target at this index within a wave: drones, armored shells, and from wave 2
        // exploding cores that set off chain reactions.
        public static CyberRushTargetKind KindAt(int wave, int index)
        {
            var w = Mathf.Max(1, wave);
            if (w >= 2)
            {
                if (index % 5 == 3)
                    return CyberRushTargetKind.Explosive;
                if (index % 4 == 2)
                    return CyberRushTargetKind.Armored;
                return CyberRushTargetKind.Drone;
            }
            if (index % 5 == 4)
                return CyberRushTargetKind.Armored;
            return CyberRushTargetKind.Drone;
        }

        // Seconds between targets inside a wave: shorter in later waves and in Insane.
        public static float SpawnInterval(int wave, CyberRushDifficulty difficulty)
        {
            var w = Mathf.Max(1, wave);
            var start = IsInsane(difficulty) ? 1.05f : 1.35f;
            var end = IsInsane(difficulty) ? 0.4f : 0.55f;
            return Mathf.Lerp(start, end, Mathf.Clamp01((w - 1) / (float)(FinalWave - 1)));
        }

        // Flight speed toward the player in m/s.
        public static float Speed(CyberRushTargetKind kind, int wave, CyberRushDifficulty difficulty)
        {
            float baseSpeed;
            switch (kind)
            {
                case CyberRushTargetKind.Drone: baseSpeed = 1.5f; break;
                case CyberRushTargetKind.Armored: baseSpeed = 1.0f; break;
                case CyberRushTargetKind.Explosive: baseSpeed = 1.2f; break;
                case CyberRushTargetKind.Boss: baseSpeed = 0.55f; break;
                default: baseSpeed = 1.2f; break;
            }
            var waveBoost = 1f + 0.06f * Mathf.Min(10, Mathf.Max(0, wave - 1));
            return baseSpeed * waveBoost * (IsInsane(difficulty) ? 1.35f : 1f);
        }

        // Health lost when a target reaches the player.
        public static int DamageToCore(CyberRushTargetKind kind, CyberRushDifficulty difficulty)
        {
            int baseDamage;
            switch (kind)
            {
                case CyberRushTargetKind.Drone: baseDamage = 8; break;
                case CyberRushTargetKind.Armored: baseDamage = 15; break;
                case CyberRushTargetKind.Explosive: baseDamage = 12; break;
                case CyberRushTargetKind.Boss: baseDamage = 30; break;
                default: baseDamage = 8; break;
            }
            return IsInsane(difficulty) ? Mathf.RoundToInt(baseDamage * 1.5f) : baseDamage;
        }

        // Overdrive meter charge for one hit.
        public static float OverdriveGain(CyberRushTargetKind kind)
        {
            switch (kind)
            {
                case CyberRushTargetKind.Armored: return 12f;
                case CyberRushTargetKind.Explosive: return 10f;
                case CyberRushTargetKind.Boss: return 25f;
                default: return 8f;
            }
        }

        // The time scale of the world right now: hitstop first, then Overdrive slow-mo, else normal.
        public static float TimeScale(bool overdriveActive, bool hitstop) =>
            hitstop ? HitstopTimeScale : overdriveActive ? OverdriveTimeScale : 1f;

        // Visual radius in metres, for hit effects and chain explosions.
        public static float Radius(CyberRushTargetKind kind)
        {
            switch (kind)
            {
                case CyberRushTargetKind.Armored: return 0.17f;
                case CyberRushTargetKind.Explosive: return 0.14f;
                case CyberRushTargetKind.Boss: return 0.34f;
                default: return 0.12f;
            }
        }

        // The indices of the targets caught in an explosion at origin: everything inside the radius,
        // leaving out the source itself (sourceIndex, or -1 for none).
        public static List<int> ChainTargets(Vector3 origin, IReadOnlyList<Vector3> positions, int sourceIndex = -1, float radius = ChainRadius)
        {
            var caught = new List<int>();
            if (positions == null)
                return caught;
            var limit = radius * radius;
            for (var i = 0; i < positions.Count; i++)
            {
                if (i == sourceIndex)
                    continue;
                if ((positions[i] - origin).sqrMagnitude <= limit)
                    caught.Add(i);
            }
            return caught;
        }

        // The arena light's colour follows the combo: cyan, magenta, then gold; white in Overdrive.
        public static Color ComboColor(int combo, bool overdrive)
        {
            if (overdrive)
                return new Color(1f, 1f, 1f);
            if (combo >= 20)
                return new Color(1f, 0.78f, 0.25f);
            if (combo >= 10)
                return new Color(1f, 0.3f, 0.75f);
            if (combo >= 4)
                return new Color(0.35f, 0.9f, 1f);
            return new Color(0.25f, 0.55f, 0.95f);
        }

        public static Color TargetColor(CyberRushTargetKind kind)
        {
            switch (kind)
            {
                case CyberRushTargetKind.Armored: return new Color(0.65f, 0.75f, 1f);
                case CyberRushTargetKind.Explosive: return new Color(1f, 0.3f, 0.55f);
                case CyberRushTargetKind.Boss: return new Color(1f, 0.82f, 0.2f);
                default: return new Color(0.2f, 0.9f, 1f);
            }
        }
    }

    // One run of the game: score, combo, waves, health and the Overdrive meter, with no scene objects,
    // so EditMode tests can play a whole run in code.
    public sealed class CyberRushSession
    {
        public CyberRushDifficulty Difficulty { get; }
        public int Score { get; private set; }
        public int Best { get; private set; }
        public int Combo { get; private set; }
        public int BestCombo { get; private set; }
        public int Wave { get; private set; } = 1;
        public int Health { get; private set; }
        public int MaxHealth { get; }
        public int Kills { get; private set; }
        public int Misses { get; private set; }
        public float Overdrive { get; private set; }
        public bool OverdriveActive { get; private set; }
        public float OverdriveLeft { get; private set; }
        public CyberRushOutcome Outcome { get; private set; } = CyberRushOutcome.Playing;
        public bool NewBest { get; private set; }

        public CyberRushSession(CyberRushDifficulty difficulty, int best = 0)
        {
            Difficulty = difficulty;
            Best = best;
            MaxHealth = CyberRushRules.MaxHealth(difficulty);
            Health = MaxHealth;
        }

        public int Multiplier => CyberRushRules.Multiplier(Combo);
        public bool CanActivateOverdrive =>
            !OverdriveActive && Overdrive >= CyberRushRules.OverdriveMax && Outcome == CyberRushOutcome.Playing;
        public float HealthFraction => MaxHealth > 0 ? (float)Health / MaxHealth : 0f;
        public float OverdriveFraction => Mathf.Clamp01(Overdrive / CyberRushRules.OverdriveMax);
        public bool IsBossWave => CyberRushRules.IsBossWave(Wave, Difficulty);

        // A hit on a target: returns the points it scored. Combo rises and the Overdrive meter charges
        // (chain-reaction kills score half and charge half).
        public int Hit(CyberRushTargetKind kind, bool chain = false)
        {
            if (Outcome != CyberRushOutcome.Playing)
                return 0;
            var multiplier = CyberRushRules.Multiplier(Combo);
            var points = CyberRushRules.BasePoints(kind) * multiplier;
            if (OverdriveActive)
                points *= CyberRushRules.OverdriveScoreMultiplier;
            if (chain)
                points = Mathf.Max(1, points / 2);
            Score += points;
            Combo++;
            BestCombo = Mathf.Max(BestCombo, Combo);
            Kills++;
            if (!OverdriveActive)
            {
                var gain = CyberRushRules.OverdriveGain(kind) * (chain ? 0.5f : 1f);
                Overdrive = Mathf.Min(CyberRushRules.OverdriveMax, Overdrive + gain);
            }
            return points;
        }

        // A target reached the player: damage, the combo resets, the meter loses a little.
        public int Leak(CyberRushTargetKind kind)
        {
            if (Outcome != CyberRushOutcome.Playing)
                return 0;
            var damage = CyberRushRules.DamageToCore(kind, Difficulty);
            Health = Mathf.Max(0, Health - damage);
            Misses++;
            Combo = 0;
            Overdrive = Mathf.Max(0f, Overdrive - 10f);
            if (Health <= 0)
                End(CyberRushOutcome.Defeat);
            return damage;
        }

        public bool ActivateOverdrive()
        {
            if (!CanActivateOverdrive)
                return false;
            OverdriveActive = true;
            OverdriveLeft = CyberRushRules.OverdriveSeconds;
            return true;
        }

        // Game-time tick: an active Overdrive drains its meter; otherwise the meter fades slowly.
        public void Tick(float gameDeltaSeconds)
        {
            if (Outcome != CyberRushOutcome.Playing || gameDeltaSeconds <= 0f)
                return;
            if (OverdriveActive)
            {
                OverdriveLeft -= gameDeltaSeconds;
                Overdrive = Mathf.Max(0f, OverdriveLeft / CyberRushRules.OverdriveSeconds * CyberRushRules.OverdriveMax);
                if (OverdriveLeft <= 0f)
                {
                    OverdriveActive = false;
                    OverdriveLeft = 0f;
                    Overdrive = 0f;
                }
            }
            else if (Overdrive > 0f)
            {
                Overdrive = Mathf.Max(0f, Overdrive - CyberRushRules.OverdriveDecayPerSecond * gameDeltaSeconds);
            }
        }

        // All targets of the wave are resolved: advance to the next wave, or win after the final wave.
        public bool CompleteWave()
        {
            if (Outcome != CyberRushOutcome.Playing)
                return false;
            if (Wave >= CyberRushRules.FinalWave)
            {
                End(CyberRushOutcome.Victory);
                return true;
            }
            Wave++;
            return true;
        }

        // Ends the run as a victory or a defeat and keeps the new best score, once.
        public void End(CyberRushOutcome outcome)
        {
            if (Outcome != CyberRushOutcome.Playing || outcome == CyberRushOutcome.Playing)
                return;
            Outcome = outcome;
            OverdriveActive = false;
            OverdriveLeft = 0f;
            NewBest = Score > Best;
            if (NewBest)
                Best = Score;
        }
    }
}
