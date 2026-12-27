using System;
using System.Collections.Generic;
using Godot;

namespace CarmineGame.Levels;

/// <summary>
/// Ostacoli extra del generatore (parte di <see cref="LevelGenerator"/>), mutatori di bioma e muro laser inseguitore:
/// pendolo, maglio, torretta cecchino, satelliti orbitanti, mina a prossimita', pioggia di meteore,
/// vortice gravitazionale, raggio spazzatore rotante e laser chase wall.
/// </summary>
public partial class LevelGenerator
{
    private const float PlayerHitHalfWidth = 12f;
    private const int MaxMeteors = 3;
    private const float SentryAimTime = 0.65f;
    private const float SentryBoltSpeed = 620f;
    private const float MineTriggerRadius = 46f;
    private const float MineBlastRadius = 78f;

    private enum BiomeTwist
    {
        None,
        LowGravity,       // 01_obsidian_cyan: salti fluttuanti (Ghiaccio Monolitico)
        Overdrive,        // 02_graphite_mint: velocita' aumentata (Foresta Vettoriale)
        MeteorStorm,      // 03_void_amber: pioggia di meteore (Fornace d'Ambra)
        GravityAnomalies, // 04_monolith_violet: vortici gravitazionali (Abisso Astrale)
        CrimsonGauntlet,  // 05_crimson_deathrun: trappole accelerate + nemici Élite (Ossido Cremisi)
        Headwind,         // 06_inverse_violet: vento contrario (Settore Sintetico)
        HeavyGravity,     // Gravità pesante + danno potenziato
        SlideProtocol     // Protocollo Scivolata: alta velocità in scivolata
    }

    private sealed class PendulumHazard
    {
        public Node2D Node = null!;
        public float Length;
        public float MaxAngle;
        public float Omega;
        public float Phase;
        public float BallRadius;
        public float Angle;
        public Vector2 Ball;
    }

    private sealed class CrusherHazard
    {
        public Node2D Node = null!;
        public float HalfWidth;
        public float Height;
        public float Hover;
        public float Cycle;
        public float Time;
        public float SlabY;
        public float Shake;
        public bool Warning;
        public bool Danger;
    }

    private sealed class SentryHazard
    {
        public Node2D Node = null!;
        public float Dir;
        public float Range;
        public float Cycle;
        public float Time;
        public float BoltX;
        public bool BoltActive;
        public bool Aiming;
    }

    private sealed class OrbitHazard
    {
        public Node2D Node = null!;
        public float Radius;
        public float Omega;
        public float Angle;
        public int Count;
    }

    private sealed class MineHazard
    {
        public Node2D Node = null!;
        public int State; // 0 = inattiva, 1 = armata (miccia), 2 = esplosione, 3 = ricarica
        public float Timer;
        public float Age;
    }

    private sealed class GravityWellHazard
    {
        public Node2D Node = null!;
        public float Radius;
        public float Strength; // positivo = attrazione, negativo = repulsione
        public float PulsePhase;
    }

    private sealed class SweeperBeamHazard
    {
        public Node2D Node = null!;
        public float Length;
        public float Omega;
        public float Phase;
        public float Angle;
        public Vector2 Tip;
    }

    private struct Meteor
    {
        public bool Active;
        public bool Impacted;
        public float X;
        public float GroundY;
        public float Age;
    }

    private readonly List<PendulumHazard> _pendulums = new();
    private readonly List<CrusherHazard> _crushers = new();
    private readonly List<SentryHazard> _sentries = new();
    private readonly List<OrbitHazard> _orbiters = new();
    private readonly List<MineHazard> _mines = new();
    private readonly List<GravityWellHazard> _gravityWells = new();
    private readonly List<SweeperBeamHazard> _sweepers = new();
    private readonly Meteor[] _meteors = new Meteor[MaxMeteors];

    private BiomeTwist _activeTwist = BiomeTwist.None;
    private Node2D? _meteorLayer;
    private bool _meteorsEnabled;
    private float _meteorTimer;
    private float _meteorInterval;
    private float _meteorTelegraph;

    // Stato del muro laser inseguitore (modalita' LaserChase)
    private Node2D? _chaseWallNode;
    private bool _chaseActive;
    private float _chaseX;
    private float _chaseSpeed;
    private float _chasePulse;

    private Vector2 _playerHitCenter;
    private Vector2 _playerHitHalf;

    // ---- Mutatori Unici per Bioma --------------------------------------------------------------------------

    private BiomeTwist ResolveBiomeTwist()
    {
        return _palette.BackgroundDir switch
        {
            "01_obsidian_cyan" => BiomeTwist.LowGravity,
            "02_graphite_mint" => BiomeTwist.Overdrive,
            "03_void_amber" => BiomeTwist.MeteorStorm,
            "04_monolith_violet" => BiomeTwist.GravityAnomalies,
            "05_crimson_deathrun" => BiomeTwist.CrimsonGauntlet,
            "06_inverse_violet" => BiomeTwist.Headwind,
            _ => BiomeTwist.None
        };
    }

    private string GetBiomeTwistLabel()
    {
        return _activeTwist switch
        {
            BiomeTwist.LowGravity => "MUTATORE: BASSA GRAVITÀ",
            BiomeTwist.Overdrive => "MUTATORE: SOVRALIMENTAZIONE (+22% VEL)",
            BiomeTwist.MeteorStorm => "MUTATORE: TEMPESTA DI METEORE",
            BiomeTwist.GravityAnomalies => "MUTATORE: ANOMALIE GRAVITAZIONALI",
            BiomeTwist.CrimsonGauntlet => "MUTATORE: FURIA CREMISI (+ÉLITE)",
            BiomeTwist.Headwind => "MUTATORE: VENTO LATERALE",
            BiomeTwist.HeavyGravity => "MUTATORE: GRAVITÀ PESANTE",
            BiomeTwist.SlideProtocol => "MUTATORE: PROTOCOLLO SCIVOLATA",
            _ => string.Empty
        };
    }

    private void ApplyBiomePhysicsToPlayer()
    {
        if (Player is not CharacterBody2d playerBody)
        {
            return;
        }

        switch (_activeTwist)
        {
            case BiomeTwist.LowGravity:
                playerBody.SetLevelPhysicsModifiers(0.72f, 0f);
                break;
            case BiomeTwist.HeavyGravity:
                playerBody.SetLevelPhysicsModifiers(1.24f, 0f);
                break;
            case BiomeTwist.Overdrive:
            case BiomeTwist.SlideProtocol:
                playerBody.SetLevelPhysicsModifiers(1.0f, 0f);
                playerBody.ApplySpeedBoost(1.22f, 9999f);
                break;
            case BiomeTwist.Headwind:
                float windDir = _currentMode == StageMode.ReverseRun ? 135f : -135f;
                playerBody.SetLevelPhysicsModifiers(1.0f, windDir);
                break;
            default:
                playerBody.SetLevelPhysicsModifiers(1.0f, 0f);
                break;
        }
    }

    // ---- Geometria dei test di collisione ------------------------------------------------------------------

    private static bool CircleHitsBox(Vector2 c, float r, Vector2 boxCenter, Vector2 boxHalf)
    {
        float dx = Mathf.Max(Mathf.Abs(c.X - boxCenter.X) - boxHalf.X, 0f);
        float dy = Mathf.Max(Mathf.Abs(c.Y - boxCenter.Y) - boxHalf.Y, 0f);
        return dx * dx + dy * dy < r * r;
    }

    private static bool RectHitsBox(Vector2 rectCenter, Vector2 rectHalf, Vector2 boxCenter, Vector2 boxHalf)
    {
        return Mathf.Abs(rectCenter.X - boxCenter.X) < rectHalf.X + boxHalf.X
        && Mathf.Abs(rectCenter.Y - boxCenter.Y) < rectHalf.Y + boxHalf.Y;
    }

    private static bool SegmentHitsBox(Vector2 a, Vector2 b, Vector2 boxCenter, Vector2 boxHalf)
    {
        for (int s = 1; s <= 8; s++)
        {
            Vector2 p = a.Lerp(b, s / 8f);
            if (Mathf.Abs(p.X - boxCenter.X) <= boxHalf.X && Mathf.Abs(p.Y - boxCenter.Y) <= boxHalf.Y)
            {
                return true;
            }
        }

        return false;
    }

    // ---- Scelta degli ostacoli per una piattaforma (frequenza ridotta) ------------------------------------

    private bool TrySpawnExtraObstacle(float platX, float platY, float width, bool isDeathRun, bool isLowerRoute, float dir, ref Xorshift64 rng)
    {
        float bonusChance = _activeTwist is BiomeTwist.GravityAnomalies or BiomeTwist.CrimsonGauntlet ? 0.06f : 0f;
        float chance = Mathf.Clamp(0.24f + 0.015f * _levelNumber + (isDeathRun ? 0.10f : 0f) + (isLowerRoute ? 0.04f : 0f) + bonusChance, 0f, 0.42f);
        if (rng.NextFloat() >= chance)
        {
            return false;
        }

        float surfaceY = platY - PlatformThickness * 0.5f;
        float speedScale = isDeathRun || _activeTwist == BiomeTwist.CrimsonGauntlet ? 1.18f : 1f;

        // 0=Pendolo, 1=Maglio, 2=Torretta, 3=Satelliti, 4=Mina, 5=Vortice Gravitazionale, 6=Raggio Spazzatore
        int kind = _activeTwist == BiomeTwist.GravityAnomalies && rng.NextFloat() < 0.42f
        ? 5
        : rng.RangeInt(0, 7);

        if ((kind == 0 && width < 165f)
            || (kind == 1 && width < 150f)
            || (kind == 2 && (width < 195f || _levelNumber < 2))
            || (kind == 3 && width < 160f)
            || (kind == 6 && width < 170f))
        {
            kind = rng.NextFloat() < 0.45f ? 5 : 4;
        }

        if (kind == 4 && width < 135f)
        {
            return false;
        }

        switch (kind)
        {
            case 0:
                SpawnPendulum(platX, surfaceY, rng.Range(96f, 128f), rng.Range(1.5f, 2.2f) * speedScale, rng.Range(0f, Mathf.Tau));
                break;
            case 1:
                SpawnCrusher(platX + rng.Range(-0.18f, 0.18f) * width, surfaceY, rng.Range(2.3f, 3.0f) / speedScale, rng.Range(0f, 2.5f));
                break;
            case 2:
                SpawnSentry(platX + dir * (width * 0.5f - 18f), surfaceY, -dir, rng.Range(2.4f, 3.1f) / speedScale, rng.Range(0f, 2f), width * 1.15f);
                break;
            case 3:
                SpawnOrbiters(platX, surfaceY - 46f, Mathf.Min(56f, width * 0.32f), (rng.NextFloat() < 0.5f ? -1f : 1f) * rng.Range(2.0f, 2.8f) * speedScale, _levelNumber >= 5 ? 3 : 2);
                break;
            case 5:
                bool repulsor = rng.NextFloat() < 0.45f;
                SpawnGravityWell(platX, surfaceY - 58f, rng.Range(145f, 185f), repulsor ? -2200f : 2100f);
                break;
            case 6:
                SpawnSweeperBeam(platX, surfaceY, Mathf.Min(92f, width * 0.44f), rng.Range(1.7f, 2.4f) * speedScale, rng.Range(0f, Mathf.Tau));
                break;
            default:
                SpawnMine(platX + rng.Range(-0.18f, 0.18f) * width, surfaceY);
                break;
        }

        if (kind != 2 && rng.NextFloat() < 0.52f)
        {
            float orbY = kind == 5 ? surfaceY - 64f : surfaceY - 18f;
            SpawnOrb(new Vector2(platX, orbY));
        }

        return true;
    }

    private void TrySpawnTowerHazard(float platX, float platY, float width, ref Xorshift64 rng)
    {
        float chance = Mathf.Clamp(0.20f + 0.015f * _levelNumber, 0f, 0.44f);
        if (rng.NextFloat() >= chance)
        {
            return;
        }

        float surfaceY = platY - OneWayThickness * 0.5f;
        int roll = rng.RangeInt(0, 3);
        if (roll == 0)
        {
            SpawnGravityWell(platX, surfaceY - 56f, 82f, rng.NextFloat() < 0.5f ? 390f : -420f);
        }
        else if (roll == 1 && width >= 175f)
        {
            SpawnOrbiters(platX, surfaceY - 40f, 44f, (rng.NextFloat() < 0.5f ? -1f : 1f) * 2.2f, 2);
        }
        else if (width >= 190f)
        {
            float side = rng.NextFloat() < 0.5f ? 1f : -1f;
            SpawnSentry(platX + side * (width * 0.5f - 16f), surfaceY, -side, 2.7f, rng.Range(0f, 2f), width * 0.85f);
        }
    }

    // ---- Creazione ------------------------------------------------------------------------------------------

    private void SpawnPendulum(float x, float surfaceY, float length, float omega, float phase)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, surfaceY - length - 16f), ZIndex = 1 };
        var p = new PendulumHazard
        {
            Node = node,
            Length = length,
            MaxAngle = 1.0f,
            Omega = omega,
            Phase = phase,
            BallRadius = 13f
        };
        p.Ball = new Vector2(0f, length);

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            node.DrawLine(new Vector2(0f, -34f), Vector2.Zero, new Color(1f, 1f, 1f, 0.16f), 2f);
            node.DrawLine(Vector2.Zero, p.Ball, new Color(1f, 1f, 1f, 0.38f), 2f);
            node.DrawCircle(Vector2.Zero, 4f, _palette.PlatformBorder);
            node.DrawCircle(p.Ball, p.BallRadius, _palette.PlatformFill);
            node.DrawArc(p.Ball, p.BallRadius, 0f, Mathf.Tau, 20, hazard, 2f);
            for (int i = 0; i < 8; i++)
            {
                Vector2 d = Vector2.FromAngle(p.Angle * 2f + i * (Mathf.Tau / 8f));
                node.DrawLine(p.Ball + d * (p.BallRadius - 1f), p.Ball + d * (p.BallRadius + 6f), hazard, 2f);
            }
        };

        _container.AddChild(node);
        _pendulums.Add(p);
    }

    private void SpawnCrusher(float x, float surfaceY, float cycle, float phase)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, surfaceY), ZIndex = 1 };
        var c = new CrusherHazard
        {
            Node = node,
            HalfWidth = 34f,
            Height = 26f,
            Hover = 132f,
            Cycle = cycle,
            Time = phase
        };
        c.SlabY = -c.Hover - c.Height * 0.5f;

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            float hw = c.HalfWidth;
            float hh = c.Height * 0.5f;
            float cx = c.Shake;

            node.DrawLine(new Vector2(-hw, -c.Hover - 70f), new Vector2(-hw, 0f), new Color(1f, 1f, 1f, 0.1f), 1f);
            node.DrawLine(new Vector2(hw, -c.Hover - 70f), new Vector2(hw, 0f), new Color(1f, 1f, 1f, 0.1f), 1f);
            if (c.Warning || c.Danger)
            {
                float a = c.Danger ? 0.5f : 0.22f + 0.2f * Mathf.Sin(c.Time * 40f);
                node.DrawRect(new Rect2(-hw, -3f, hw * 2f, 3f), new Color(hazard, a));
            }

            node.DrawRect(new Rect2(cx - hw, c.SlabY - hh, hw * 2f, hh * 2f), _palette.PlatformFill);
            node.DrawRect(new Rect2(cx - hw, c.SlabY - hh, hw * 2f, hh * 2f), hazard, false, 2f);
            for (float sx = -hw + 8f; sx < hw - 4f; sx += 12f)
            {
                node.DrawLine(new Vector2(cx + sx, c.SlabY + hh), new Vector2(cx + sx, c.SlabY + hh + 8f), hazard, 2f);
            }
        };

        _container.AddChild(node);
        _crushers.Add(c);
    }

    private void SpawnSentry(float x, float surfaceY, float dir, float cycle, float phase, float range)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, surfaceY), ZIndex = 1 };
        var s = new SentryHazard
        {
            Node = node,
            Dir = dir >= 0f ? 1f : -1f,
            Range = range,
            Cycle = cycle,
            Time = phase
        };

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            node.DrawRect(new Rect2(-8f, -24f, 16f, 24f), _palette.PlatformFill);
            node.DrawRect(new Rect2(-8f, -24f, 16f, 24f), _palette.PlatformBorder, false, 1f);
            node.DrawLine(new Vector2(0f, -22f), new Vector2(s.Dir * 16f, -22f), hazard, 4f);
            node.DrawCircle(new Vector2(0f, -12f), 3f, s.Aiming ? hazard : new Color(hazard, 0.35f));

            if (s.Aiming)
            {
                float a = 0.25f + 0.4f * (0.5f + 0.5f * Mathf.Sin(s.Time * 30f));
                for (float d = 20f; d < s.Range; d += 18f)
                {
                    node.DrawLine(new Vector2(s.Dir * d, -22f), new Vector2(s.Dir * (d + 9f), -22f), new Color(hazard, a), 1.5f);
                }
            }

            if (s.BoltActive)
            {
                node.DrawCircle(new Vector2(s.BoltX, -22f), 5f, hazard);
                node.DrawLine(new Vector2(s.BoltX, -22f), new Vector2(s.BoltX - s.Dir * 18f, -22f), new Color(hazard, 0.5f), 3f);
            }
        };

        _container.AddChild(node);
        _sentries.Add(s);
    }

    private void SpawnOrbiters(float x, float centerY, float radius, float omega, int count)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, centerY), ZIndex = 1 };
        var o = new OrbitHazard { Node = node, Radius = radius, Omega = omega, Count = count };

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            node.DrawArc(Vector2.Zero, o.Radius, 0f, Mathf.Tau, 40, new Color(hazard, 0.14f), 1f);
            node.DrawCircle(Vector2.Zero, 3f, new Color(hazard, 0.6f));
            for (int i = 0; i < o.Count; i++)
            {
                float a = o.Angle + i * (Mathf.Tau / o.Count);
                Vector2 p = Vector2.FromAngle(a) * o.Radius;
                node.DrawCircle(p, 8f, _palette.PlatformFill);
                node.DrawArc(p, 8f, 0f, Mathf.Tau, 14, hazard, 2f);
                for (int k = 0; k < 4; k++)
                {
                    Vector2 d = Vector2.FromAngle(a * 3f + k * (Mathf.Pi * 0.5f));
                    node.DrawLine(p + d * 7f, p + d * 12f, hazard, 2f);
                }
            }
        };

        _container.AddChild(node);
        _orbiters.Add(o);
    }

    private void SpawnMine(float x, float surfaceY)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, surfaceY), ZIndex = 1 };
        var m = new MineHazard { Node = node };

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            switch (m.State)
            {
                case 0:
                    node.DrawArc(Vector2.Zero, MineTriggerRadius, Mathf.Pi, Mathf.Tau, 24, new Color(hazard, 0.12f), 1f);
                    break;
                case 1:
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(m.Age * (14f + m.Age * 22f));
                    node.DrawArc(Vector2.Zero, MineBlastRadius * (0.55f + 0.45f * pulse), Mathf.Pi, Mathf.Tau, 28, new Color(hazard, 0.35f + 0.4f * pulse), 2f);
                    break;
                }
                case 2:
                {
                    float u = Mathf.Clamp(m.Age / 0.3f, 0f, 1f);
                    node.DrawCircle(new Vector2(0f, -6f), MineBlastRadius * u, new Color(hazard, 0.35f * (1f - u)));
                    node.DrawArc(new Vector2(0f, -6f), MineBlastRadius * u, 0f, Mathf.Tau, 32, new Color(1f, 1f, 1f, 1f - u), 3f);
                    return;
                }
            }

            bool lit = m.State == 1 && ((int)(m.Age * (14f + m.Age * 22f) / Mathf.Pi) & 1) == 0;
            Color body = m.State == 3 ? new Color(_palette.PlatformBorder, 0.6f) : _palette.PlatformFill;
            node.DrawArc(Vector2.Zero, 10f, Mathf.Pi, Mathf.Tau, 12, hazard, 3f);
            node.DrawRect(new Rect2(-10f, -3f, 20f, 3f), body);
            node.DrawCircle(new Vector2(0f, -10f), 2.5f, lit ? Colors.White : new Color(hazard, m.State == 3 ? 0.2f : 0.9f));
        };

        _container.AddChild(node);
        _mines.Add(m);
    }

    private void SpawnGravityWell(float x, float centerY, float radius, float strength)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, centerY), ZIndex = 0 };
        var well = new GravityWellHazard
        {
            Node = node,
            Radius = radius,
            Strength = strength
        };

        bool attract = strength > 0f;
        Color coreColor = attract ? new Color("#b88cff") : new Color("#38f2ff");

        node.Draw += () =>
        {
            float t = Mathf.PosMod(well.PulsePhase, 1f);
            float ringU = attract ? (1f - t) : t;
            node.DrawArc(Vector2.Zero, well.Radius, 0f, Mathf.Tau, 36, new Color(coreColor, 0.16f), 1f);
            node.DrawArc(Vector2.Zero, well.Radius * ringU, 0f, Mathf.Tau, 32, new Color(coreColor, 0.45f * (1f - t)), 2f);
            node.DrawCircle(Vector2.Zero, 7f, _palette.PlatformFill);
            node.DrawArc(Vector2.Zero, 7f, 0f, Mathf.Tau, 16, coreColor, 2f);
        };

        _container.AddChild(node);
        _gravityWells.Add(well);
    }

    private void SpawnSweeperBeam(float x, float surfaceY, float length, float omega, float phase)
    {
        if (_container is null)
        {
            return;
        }

        var node = new Node2D { Position = new Vector2(x, surfaceY - 4f), ZIndex = 1 };
        var sw = new SweeperBeamHazard
        {
            Node = node,
            Length = length,
            Omega = omega,
            Phase = phase,
            Angle = -Mathf.Pi * 0.5f,
            Tip = new Vector2(0f, -length)
        };

        node.Draw += () =>
        {
            Color hazard = _palette.Hazard;
            node.DrawArc(Vector2.Zero, sw.Length, Mathf.Pi, Mathf.Tau, 32, new Color(hazard, 0.12f), 1f);
            node.DrawCircle(Vector2.Zero, 6f, _palette.PlatformFill);
            node.DrawArc(Vector2.Zero, 6f, 0f, Mathf.Tau, 14, hazard, 2f);
            node.DrawLine(Vector2.Zero, sw.Tip, new Color(hazard, 0.35f), 6f);
            node.DrawLine(Vector2.Zero, sw.Tip, Colors.White, 2f);
        };

        _container.AddChild(node);
        _sweepers.Add(sw);
    }

    private void SetupExtraHazards(ref Xorshift64 rng)
    {
        _meteorsEnabled = false;
        Array.Clear(_meteors);

        if (_container is null)
        {
            return;
        }

        // In modalita' LaserChase e BossArena non attiva la pioggia di meteore (CorruptedChaseWall gestisce l'inseguimento)
        if (_currentMode is StageMode.LaserChase or StageMode.BossArena)
        {
            return;
        }

        bool storm = _currentMode == StageMode.DeathRun
        || _activeTwist == BiomeTwist.MeteorStorm
        || (_levelNumber >= 3 && rng.NextFloat() < 0.30f);
        if (!storm)
        {
            return;
        }

        _meteorsEnabled = true;
        _meteorTelegraph = _currentMode == StageMode.DeathRun ? 1.05f : 1.25f;
        _meteorInterval = _currentMode == StageMode.DeathRun
        ? Mathf.Max(2.2f, 3.2f - 0.08f * _levelNumber)
        : Mathf.Max(2.8f, 4.6f - 0.12f * _levelNumber);
        _meteorTimer = 3.8f;

        _meteorLayer = new Node2D { ZIndex = 8 };
        _meteorLayer.Draw += DrawMeteors;
        _container.AddChild(_meteorLayer);
        ShowToast("PIOGGIA DI METEORE!", WarningAmber);
    }

    private void ClearExtraHazards()
    {
        _pendulums.Clear();
        _crushers.Clear();
        _sentries.Clear();
        _orbiters.Clear();
        _mines.Clear();
        _gravityWells.Clear();
        _sweepers.Clear();
        Array.Clear(_meteors);
        _meteorsEnabled = false;
        _meteorLayer = null;
        _chaseActive = false;
        _chaseWallNode = null;
    }

    // ---- Aggiornamento per frame fisico (nessuna allocazione) -------------------------------------------------

    private void UpdateExtraHazards(float dt)
    {
        if (Player is null || !IsInstanceValid(Player) || _container is null || !IsInstanceValid(_container))
        {
            return;
        }

        if (_pendulums.Count + _crushers.Count + _sentries.Count + _orbiters.Count + _mines.Count + _gravityWells.Count + _sweepers.Count == 0
            && !_meteorsEnabled && !_chaseActive)
        {
            return;
        }

        if (!Player.IsInsideTree() || !_container.IsInsideTree())
        {
            return;
        }

        _playerHitCenter = _container.ToLocal(Player.GlobalPosition + _bodyOffset);
        float activeHalfH = Player is CharacterBody2d { IsCrouching: true }
        ? Mathf.Max(6f, (_halfHeight - 4f) * 0.55f)
        : Mathf.Max(8f, _halfHeight - 4f);
        _playerHitHalf = new Vector2(PlayerHitHalfWidth, activeHalfH);

        UpdatePendulums(dt);
        UpdateCrushers(dt);
        UpdateSentries(dt);
        UpdateOrbiters(dt);
        UpdateMines(dt);
        UpdateGravityWells(dt);
        UpdateSweepers(dt);
        UpdateMeteors(dt);
    }

    private void UpdateChaseWall(float dt)
    {
        if (!_chaseActive || _chaseWallNode is null)
        {
            return;
        }

        _chasePulse += dt * 12f;

        if (!_inGoalSafeZone)
        {
            // Se il player e' molto avanti, il muro accelera leggermente (rubber-banding leggero)
            float gap = _playerHitCenter.X - _chaseX;
            float speed = gap > 420f ? _chaseSpeed * 1.25f : _chaseSpeed;
            _chaseX += speed * dt;
        }

        _chaseWallNode.QueueRedraw();

        if (!_inGoalSafeZone && _playerHitCenter.X - _playerHitHalf.X <= _chaseX + 10f)
        {
            ShowToast("TRAVOLTO DAL MURO LASER!", _palette.Hazard);
            TriggerCameraShake(10f, 0.35f);
            if (Vitality is not null && IsInstanceValid(Vitality) && Vitality.CurrentVitality > 0f)
            {
                Vitality.ModifyVitality(-9999f);
            }
            else
            {
                CallDeferred(MethodName.ShowGameOver);
            }
        }
    }

    private void DrawChaseWall()
    {
        if (_chaseWallNode is null)
        {
            return;
        }

        float top = _playerHitCenter.Y - 720f;
        float height = 1440f;
        float glow = 0.55f + 0.25f * Mathf.Sin(_chasePulse);

        _chaseWallNode.DrawRect(new Rect2(_chaseX - 90f, top, 102f, height), new Color(_palette.Hazard, 0.26f));
        _chaseWallNode.DrawRect(new Rect2(_chaseX - 6f, top, 16f, height), new Color(_palette.Hazard, glow));
        _chaseWallNode.DrawLine(new Vector2(_chaseX + 10f, top), new Vector2(_chaseX + 10f, top + height), Colors.White, 3f);
    }

    private void UpdatePendulums(float dt)
    {
        for (int i = 0; i < _pendulums.Count; i++)
        {
            PendulumHazard p = _pendulums[i];
            p.Phase += p.Omega * dt;
            p.Angle = p.MaxAngle * Mathf.Sin(p.Phase);
            p.Ball = new Vector2(Mathf.Sin(p.Angle), Mathf.Cos(p.Angle)) * p.Length;
            p.Node.QueueRedraw();

            if (CircleHitsBox(p.Node.Position + p.Ball, p.BallRadius, _playerHitCenter, _playerHitHalf))
            {
                ApplyHazardHit("PENDOLO!");
            }
        }
    }

    private void UpdateCrushers(float dt)
    {
        for (int i = 0; i < _crushers.Count; i++)
        {
            CrusherHazard c = _crushers[i];
            c.Time += dt;
            float t = Mathf.PosMod(c.Time, c.Cycle) / c.Cycle;
            float up = -c.Hover - c.Height * 0.5f;
            float down = -c.Height * 0.5f;

            c.Warning = t >= 0.5f && t < 0.72f;
            c.Danger = t >= 0.73f && t < 0.90f;
            c.Shake = c.Warning ? Mathf.Sin(c.Time * 70f) * 2f : 0f;

            if (t < 0.72f)
            {
                c.SlabY = up;
            }
            else if (t < 0.77f)
            {
                float u = (t - 0.72f) / 0.05f;
                c.SlabY = Mathf.Lerp(up, down, u * u);
            }
            else if (t < 0.90f)
            {
                c.SlabY = down;
            }
            else
            {
                c.SlabY = Mathf.Lerp(down, up, (t - 0.90f) / 0.10f);
            }

            c.Node.QueueRedraw();

            if (c.Danger && RectHitsBox(c.Node.Position + new Vector2(0f, c.SlabY + 4f), new Vector2(c.HalfWidth, c.Height * 0.5f + 5f), _playerHitCenter, _playerHitHalf))
            {
                ApplyHazardHit("MAGLIO!");
            }
        }
    }

    private void UpdateSentries(float dt)
    {
        for (int i = 0; i < _sentries.Count; i++)
        {
            SentryHazard s = _sentries[i];
            s.Time += dt;
            if (s.Time >= s.Cycle)
            {
                s.Time -= s.Cycle;
                s.BoltActive = true;
                s.BoltX = s.Dir * 16f;
            }

            s.Aiming = !s.BoltActive && s.Time >= s.Cycle - SentryAimTime;

            if (s.BoltActive)
            {
                s.BoltX += s.Dir * SentryBoltSpeed * dt;
                if (Mathf.Abs(s.BoltX) > s.Range)
                {
                    s.BoltActive = false;
                }
                else if (RectHitsBox(s.Node.Position + new Vector2(s.BoltX, -22f), new Vector2(7f, 5f), _playerHitCenter, _playerHitHalf))
                {
                    s.BoltActive = false;
                    ApplyHazardHit("CECCHINO!");
                }
            }

            s.Node.QueueRedraw();
        }
    }

    private void UpdateOrbiters(float dt)
    {
        for (int i = 0; i < _orbiters.Count; i++)
        {
            OrbitHazard o = _orbiters[i];
            o.Angle += o.Omega * dt;
            o.Node.QueueRedraw();

            for (int k = 0; k < o.Count; k++)
            {
                Vector2 p = o.Node.Position + Vector2.FromAngle(o.Angle + k * (Mathf.Tau / o.Count)) * o.Radius;
                if (CircleHitsBox(p, 9f, _playerHitCenter, _playerHitHalf))
                {
                    ApplyHazardHit("SATELLITE!");
                    break;
                }
            }
        }
    }

    private void UpdateMines(float dt)
    {
        for (int i = 0; i < _mines.Count; i++)
        {
            MineHazard m = _mines[i];
            Vector2 center = m.Node.Position + new Vector2(0f, -6f);
            m.Age += dt;

            switch (m.State)
            {
                case 0:
                    if (CircleHitsBox(center, MineTriggerRadius, _playerHitCenter, _playerHitHalf))
                    {
                        m.State = 1;
                        m.Timer = 0.45f;
                        m.Age = 0f;
                    }

                    break;
                case 1:
                    m.Timer -= dt;
                    if (m.Timer <= 0f)
                    {
                        m.State = 2;
                        m.Timer = 0.3f;
                        m.Age = 0f;
                        TriggerCameraShake(5f, 0.15f);
                        if (CircleHitsBox(center, MineBlastRadius, _playerHitCenter, _playerHitHalf))
                        {
                            float side = _playerHitCenter.X >= center.X ? 1f : -1f;
                            if (Player is not null)
                            {
                                Player.Velocity = new Vector2(side * 260f, -380f);
                            }

                            ApplyHazardHit("MINA!");
                        }
                    }

                    break;
                case 2:
                    m.Timer -= dt;
                    if (m.Timer <= 0f)
                    {
                        m.State = 3;
                        m.Timer = 3f;
                    }

                    break;
                default:
                    m.Timer -= dt;
                    if (m.Timer <= 0f)
                    {
                        m.State = 0;
                    }

                    break;
            }

            m.Node.QueueRedraw();
        }
    }

    private void UpdateGravityWells(float dt)
    {
        for (int i = 0; i < _gravityWells.Count; i++)
        {
            GravityWellHazard w = _gravityWells[i];
            w.PulsePhase += dt * 1.4f;
            w.Node.QueueRedraw();

            Vector2 toCenter = w.Node.Position - _playerHitCenter;
            float distSq = toCenter.LengthSquared();
            if (distSq > 9f && distSq < w.Radius * w.Radius && Player is not null)
            {
                float dist = Mathf.Sqrt(distSq);
                float norm = 1f - (dist / w.Radius); // 0 sul bordo, 1 al centro
                float curve = 0.35f + 0.65f * norm;
                Vector2 dir = toCenter / dist;
                Vector2 force = dir * (w.Strength * curve);

                if (w.Strength > 0f && Player.IsOnFloor())
                {
                    force.Y -= w.Strength * 0.38f * norm;
                }

                Player.Velocity += force * dt;

                if (Player is CharacterBody2d playerBody)
                {
                    playerBody.ApplySurfaceModifier(0.75f, 0.25f);
                }
            }
        }
    }

    private void UpdateSweepers(float dt)
    {
        for (int i = 0; i < _sweepers.Count; i++)
        {
            SweeperBeamHazard sw = _sweepers[i];
            sw.Phase += sw.Omega * dt;
            sw.Angle = -Mathf.Pi * 0.5f + Mathf.Sin(sw.Phase) * (Mathf.Pi * 0.46f);
            sw.Tip = Vector2.FromAngle(sw.Angle) * sw.Length;
            sw.Node.QueueRedraw();

            Vector2 origin = sw.Node.Position;
            if (SegmentHitsBox(origin, origin + sw.Tip, _playerHitCenter, _playerHitHalf))
            {
                ApplyHazardHit("SPAZZATORE!");
            }
        }
    }

    private void UpdateMeteors(float dt)
    {
        if (!_meteorsEnabled)
        {
            return;
        }

        float impactEnd = _meteorTelegraph + 0.2f;
        for (int i = 0; i < MaxMeteors; i++)
        {
            ref Meteor m = ref _meteors[i];
            if (!m.Active)
            {
                continue;
            }

            if (_inGoalSafeZone)
            {
                m.Active = false;
                continue;
            }

            m.Age += dt;
            if (m.Age >= _meteorTelegraph && m.Age < impactEnd)
            {
                if (!m.Impacted)
                {
                    m.Impacted = true;
                    TriggerCameraShake(8f, 0.25f);
                }

                bool inColumn = Mathf.Abs(_playerHitCenter.X - m.X) < 22f + _playerHitHalf.X
                && _playerHitCenter.Y + _playerHitHalf.Y > m.GroundY - 720f
                && _playerHitCenter.Y - _playerHitHalf.Y < m.GroundY + 8f;
                if (inColumn)
                {
                    ApplyHazardHit("METEORA!");
                }
            }
            else if (m.Age >= impactEnd + 0.25f)
            {
                m.Active = false;
            }
        }

        if (!_inGoalSafeZone)
        {
            _meteorTimer -= dt;
            if (_meteorTimer <= 0f)
            {
                _meteorTimer = _meteorInterval * (0.8f + 0.4f * GD.Randf());
                for (int i = 0; i < MaxMeteors; i++)
                {
                    if (!_meteors[i].Active)
                    {
                        _meteors[i] = new Meteor
                        {
                            Active = true,
                            X = _playerHitCenter.X + Player!.Velocity.X * 0.5f,
                            GroundY = _playerHitCenter.Y + _halfHeight
                        };
                        break;
                    }
                }
            }
        }

        _meteorLayer?.QueueRedraw();
    }

    private void DrawMeteors()
    {
        if (_meteorLayer is null)
        {
            return;
        }

        Color hazard = _palette.Hazard;
        for (int i = 0; i < MaxMeteors; i++)
        {
            Meteor m = _meteors[i];
            if (!m.Active)
            {
                continue;
            }

            float top = m.GroundY - 720f;
            if (m.Age < _meteorTelegraph)
            {
                float u = m.Age / _meteorTelegraph;
                float pulse = 0.5f + 0.5f * Mathf.Sin(m.Age * 18f);
                Color warn = new(WarningAmber, 0.3f + 0.5f * u);
                _meteorLayer.DrawArc(new Vector2(m.X, m.GroundY), Mathf.Lerp(46f, 18f, u), 0f, Mathf.Tau, 28, warn, 2f);
                _meteorLayer.DrawLine(new Vector2(m.X - 22f, top), new Vector2(m.X - 22f, m.GroundY), new Color(WarningAmber, 0.08f + 0.1f * pulse), 1f);
                _meteorLayer.DrawLine(new Vector2(m.X + 22f, top), new Vector2(m.X + 22f, m.GroundY), new Color(WarningAmber, 0.08f + 0.1f * pulse), 1f);

                float headY = Mathf.Lerp(top, m.GroundY, u * u);
                _meteorLayer.DrawLine(new Vector2(m.X, headY - 90f), new Vector2(m.X, headY), new Color(hazard, 0.55f), 4f);
                _meteorLayer.DrawCircle(new Vector2(m.X, headY), 7f, hazard);
            }
            else
            {
                float v = Mathf.Clamp((m.Age - _meteorTelegraph) / 0.45f, 0f, 1f);
                float w = 22f * (1f - v * 0.6f);
                _meteorLayer.DrawRect(new Rect2(m.X - w, top, w * 2f, 720f), new Color(hazard, 0.55f * (1f - v)));
                _meteorLayer.DrawRect(new Rect2(m.X - w * 0.35f, top, w * 0.7f, 720f), new Color(1f, 1f, 1f, 0.8f * (1f - v)));
                _meteorLayer.DrawArc(new Vector2(m.X, m.GroundY), 20f + 60f * v, Mathf.Pi, Mathf.Tau, 24, new Color(1f, 1f, 1f, 1f - v), 2f);
            }
        }
    }
}
