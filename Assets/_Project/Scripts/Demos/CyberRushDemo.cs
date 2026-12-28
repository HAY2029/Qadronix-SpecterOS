using System.Collections.Generic;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    // Qadronix Cyber Rush XR: fast neon space action around the player. Targets fly in from a dome in
    // front of where the player faced at the start of the round and the player blasts them by looking
    // at them (gaze dwell), by a hand pinch, or by a tap/click on them (GazePointer trigger). Kinds:
    // fast drones, armored shells with more health, exploding cores that damage nearby targets in a
    // chain reaction, and a boss at the end of boss waves. Every hit raises the combo (x2 at 4, x4
    // at 10, x8 at 20) and charges the Overdrive meter; when full it can be triggered for slow-mo and
    // double points. Health ends the run; clearing the final wave wins. Score, wave, health, combo,
    // Overdrive and the best score (PlayerPrefs, per difficulty) are shown on an M3 HUD. The look is
    // all built in code: property-block colored targets, additive particles, a combo-colored light,
    // short hitstops, screen shake and procedural sounds (AudioClip.Create). Menus, the pause menu
    // and the results screen are M3 dialogs. Leaving for the app library restores everything; the
    // scene unload removes the arena, targets, HUD and materials. Logs [CyberRush].
    public class CyberRushDemo : Demo, IPinchHandler
    {
        const float k_MenuDistance = 1.6f;
        const float k_HudDistance = 2.4f;
        const float k_BarWidth = 310f;

        [SerializeField] Material m_OrbMaterial;
        [SerializeField] Material m_HaloMaterial;
        [SerializeField] Material m_ImpactMaterial;

        enum UiState
        {
            Menu,
            Playing,
            Paused,
            Results,
        }

        CoreServices m_Core;
        UiState m_State;
        CyberRushDifficulty m_Difficulty = CyberRushDifficulty.Normal;
        CyberRushSession m_Session;
        int m_BestNormal;
        int m_BestInsane;

        Transform m_Arena;
        readonly List<CyberRushTarget> m_Targets = new();
        readonly List<Material> m_RuntimeMaterials = new();
        readonly List<AudioClip> m_Clips = new();
        Light m_ComboLight;
        ParticleSystem m_Particles;
        AudioSource m_Audio;
        AudioClip m_ShotSound;
        AudioClip m_ExplosionSound;
        AudioClip m_ComboSound;
        AudioClip m_BossAlertSound;
        AudioClip m_OverdriveSound;
        AudioClip m_VictorySound;
        AudioClip m_DefeatSound;

        RectTransform m_Menu;
        RectTransform m_Hud;
        RectTransform m_PauseMenu;
        RectTransform m_Results;
        TMP_Text m_MenuBody;
        TMP_Text m_MenuBest;
        M3Button m_NormalButton;
        M3Button m_InsaneButton;
        TMP_Text m_ScoreText;
        TMP_Text m_WaveText;
        TMP_Text m_ComboText;
        TMP_Text m_OverdriveLabel;
        TMP_Text m_Callout;
        Image m_HpFill;
        Image m_OverdriveFill;
        M3Button m_OverdriveButton;
        TMP_Text m_ResultsTitle;
        TMP_Text m_ResultsBody;
        TMP_Text m_PauseBody;

        CyberRushTarget m_DwellTarget;
        float m_Dwell;
        float m_NextFire;
        int m_WaveRemaining;
        int m_WaveIndex;
        float m_NextSpawn;
        float m_BreakTimer = -1f;
        int m_Spawned;
        float m_ShakeStrength;
        float m_CalloutUntil;
        float m_HitstopUntil;
        bool m_HitstopActive;

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            core.Placer.ObjectPrefab = null;
            if (core.Settings != null)
                core.Settings.OpenChanged += OnSettingsOpenChanged;
            m_BestNormal = PlayerPrefs.GetInt(CyberRushRules.BestKeyNormal, 0);
            m_BestInsane = PlayerPrefs.GetInt(CyberRushRules.BestKeyInsane, 0);
            EnsureMaterials();
            BuildSounds();
            BuildEffects();
            BuildMenu();
            BuildHud();
            BuildPauseMenu();
            BuildResults();
            ShowMenu();
            Debug.Log($"[CyberRush] Ready; best normal {m_BestNormal}, insane {m_BestInsane}");
        }

        public override void OnDemoExit(CoreServices core)
        {
            Time.timeScale = 1f;
            m_HitstopActive = false;
            if (ReferenceEquals(PinchRouter.Handler, this))
                PinchRouter.Clear();
            if (core != null && core.Settings != null)
                core.Settings.OpenChanged -= OnSettingsOpenChanged;
            if ((m_State == UiState.Playing || m_State == UiState.Paused) && m_Session != null)
                Debug.Log($"[CyberRush] Left mid-round at score {m_Session.Score}, wave {m_Session.Wave}");
            m_State = UiState.Menu;
            ClearArena();
            foreach (var material in m_RuntimeMaterials)
            {
                if (material != null)
                    Destroy(material);
            }
            m_RuntimeMaterials.Clear();
            foreach (var clip in m_Clips)
            {
                if (clip != null)
                    Destroy(clip);
            }
            m_Clips.Clear();
            m_Core = null;
            Debug.Log("[CyberRush] Leaving");
        }

        void OnDisable()
        {
            // Never leave the world slowed or frozen if the game is disabled mid-round.
            if (m_State == UiState.Playing || m_State == UiState.Paused)
            {
                Time.timeScale = 1f;
                m_HitstopActive = false;
            }
        }

        // Opening the settings panel mid-round pauses the game, as Orb Rush does.
        void OnSettingsOpenChanged(bool open)
        {
            if (open && m_State == UiState.Playing)
                Pause();
        }

        // During a round pinches are part of shooting and click nothing, except on the HUD's buttons.
        public bool TryBeginPinch(GameObject gazeTarget, PinchSource source)
        {
            if (m_State != UiState.Playing)
                return false;
            var target = TargetUnder(gazeTarget);
            if (target != null && target.IsAlive)
            {
                FireAt(target);
                return true;
            }
            if (gazeTarget != null && m_Hud != null && gazeTarget.transform.IsChildOf(m_Hud))
                return false;
            return source == PinchSource.Hand;
        }

        public void EndPinch() { }

        void Update()
        {
            if (m_Core == null)
                return;
            UpdateHitstop();
            if (m_State != UiState.Playing)
                return;
            var dt = Time.deltaTime;
            m_Session.Tick(dt);
            if (!m_HitstopActive)
                Time.timeScale = m_Session.OverdriveActive ? CyberRushRules.OverdriveTimeScale : 1f;
            UpdateWave(dt);
            UpdateGaze(dt);
            UpdateEnvironment();
            if (m_Session.Outcome != CyberRushOutcome.Playing)
                EndRound();
        }

        // ---- Round flow -------------------------------------------------------------------------

        void StartRound()
        {
            Time.timeScale = 1f;
            m_HitstopActive = false;
            m_HitstopUntil = 0f;
            ClearArena();
            var head = m_Core.Head;
            var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f)
                flat = Vector3.forward;
            // The arena lives in the room's space, so targets stay put as tracking corrects itself.
            m_Arena = new GameObject("CyberRush Arena").transform;
            m_Arena.SetParent(m_Core.Boundary.transform, false);
            m_Arena.SetPositionAndRotation(head.position, Quaternion.LookRotation(flat.normalized, Vector3.up));
            m_ComboLight = BuildComboLight(m_Arena);
            m_Hud.SetParent(m_Arena, false);
            m_Hud.localPosition = new Vector3(0f, 0.42f, k_HudDistance);
            m_Hud.localRotation = Quaternion.identity;
            m_Menu.gameObject.SetActive(false);
            m_PauseMenu.gameObject.SetActive(false);
            m_Results.gameObject.SetActive(false);
            m_Particles.transform.SetParent(transform, false);

            m_Session = new CyberRushSession(m_Difficulty, BestFor(m_Difficulty));
            m_DwellTarget = null;
            m_Dwell = 0f;
            m_NextFire = 0f;
            m_ShakeStrength = 0f;
            m_BreakTimer = -1f;
            m_State = UiState.Playing;
            PinchRouter.Handler = this;
            M3Fade.Show(m_Hud.gameObject);
            BeginWave();
            Debug.Log($"[CyberRush] Round started ({m_Difficulty})");
        }

        void BeginWave()
        {
            m_WaveIndex = 0;
            var boss = CyberRushRules.IsBossWave(m_Session.Wave, m_Difficulty);
            m_WaveRemaining = CyberRushRules.TargetsInWave(m_Session.Wave, m_Difficulty) + (boss ? 1 : 0);
            m_NextSpawn = 0.5f;
            m_BreakTimer = -1f;
            Callout(boss ? $"الموجة {m_Session.Wave} — زعيم!" : $"الموجة {m_Session.Wave}", boss ? M3Theme.Warning : M3Theme.Connected);
            if (boss)
            {
                Play(m_BossAlertSound, 0.75f);
                Shake(0.018f);
                Debug.Log($"[CyberRush] Wave {m_Session.Wave} is a boss wave");
            }
            else
            {
                Debug.Log($"[CyberRush] Wave {m_Session.Wave} started");
            }
        }

        void UpdateWave(float dt)
        {
            if (m_WaveRemaining > 0)
            {
                m_NextSpawn -= dt;
                if (m_NextSpawn <= 0f)
                {
                    SpawnNext();
                    m_NextSpawn = CyberRushRules.SpawnInterval(m_Session.Wave, m_Difficulty);
                }
                return;
            }
            if (m_Targets.Count > 0)
                return;
            if (m_BreakTimer < 0f)
            {
                m_BreakTimer = CyberRushRules.WaveBreakSeconds;
                Callout($"الموجة {m_Session.Wave} اكتملت!", M3Theme.Connected);
                return;
            }
            m_BreakTimer -= dt;
            if (m_BreakTimer > 0f)
                return;
            m_BreakTimer = -1f;
            m_Session.CompleteWave();
            if (m_Session.Outcome == CyberRushOutcome.Victory)
                EndRound();
            else if (m_Session.Outcome == CyberRushOutcome.Playing)
                BeginWave();
        }

        void SpawnNext()
        {
            var wave = m_Session.Wave;
            var kind = m_WaveIndex >= CyberRushRules.TargetsInWave(wave, m_Difficulty)
                ? CyberRushTargetKind.Boss
                : CyberRushRules.KindAt(wave, m_WaveIndex);
            m_WaveIndex++;
            m_WaveRemaining--;
            SpawnTarget(kind);
        }

        void SpawnTarget(CyberRushTargetKind kind)
        {
            if (m_Arena == null)
                return;
            var yaw = Random.Range(-40f, 40f) * Mathf.Deg2Rad;
            var pitch = Random.Range(-18f, 24f) * Mathf.Deg2Rad;
            var direction = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
            var start = direction * CyberRushRules.SpawnDistance;
            var radius = CyberRushRules.Radius(kind);
            var go = new GameObject($"{kind} {++m_Spawned}");
            go.transform.SetParent(m_Arena, false);
            go.transform.localPosition = start;
            var core = CreateSphere("Core", go.transform, m_OrbMaterial, radius * 2f);
            var halo = CreateSphere("Halo", go.transform, m_HaloMaterial, radius * 3.6f);
            var collider = go.AddComponent<SphereCollider>();
            collider.radius = Mathf.Max(radius * 1.8f, 0.2f);
            var target = go.AddComponent<CyberRushTarget>();
            target.Initialize(this, kind, CyberRushRules.TargetHealth(kind, m_Session.Wave, m_Difficulty), start,
                CyberRushRules.Speed(kind, m_Session.Wave, m_Difficulty), CyberRushRules.ReachDistance, radius, core, halo);
            m_Targets.Add(target);
        }

        static Renderer CreateSphere(string name, Transform parent, Material material, float diameter)
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            Destroy(sphere.GetComponent<Collider>());
            sphere.transform.SetParent(parent, false);
            sphere.transform.localScale = Vector3.one * diameter;
            var renderer = sphere.GetComponent<MeshRenderer>();
            if (material != null)
                renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        void EndRound()
        {
            if (m_State == UiState.Results || m_State == UiState.Menu || m_Session == null)
                return;
            Time.timeScale = 1f;
            m_HitstopActive = false;
            m_State = UiState.Results;
            if (ReferenceEquals(PinchRouter.Handler, this))
                PinchRouter.Clear();
            var victory = m_Session.Outcome == CyberRushOutcome.Victory;
            if (m_Session.NewBest)
            {
                PlayerPrefs.SetInt(CyberRushRules.BestKey(m_Difficulty), m_Session.Best);
                PlayerPrefs.Save();
                SetBest(m_Difficulty, m_Session.Best);
                RefreshMenu();
            }
            Play(victory ? m_VictorySound : m_DefeatSound, 0.8f);
            ClearArena();
            if (victory)
                Callout("انتصار!", M3Theme.Connected);
            SetArabic(m_ResultsTitle, victory ? "انتصار!" : "خسارة");
            m_ResultsTitle.color = victory ? M3Theme.Connected : M3Theme.Error;
            var difficultyName = m_Difficulty == CyberRushDifficulty.Insane ? "جنون" : "عادي";
            SetArabic(m_ResultsBody,
                $"النقاط: {m_Session.Score}   (الأفضل: {m_Session.Best})\n" +
                $"الموجة: {m_Session.Wave}/{CyberRushRules.FinalWave}   الصعوبة: {difficultyName}\n" +
                $"أفضل سلسلة: {m_Session.BestCombo}   إصابات: {m_Session.Kills}   تسريبات: {m_Session.Misses}");
            PlaceInFront(m_Results);
            Debug.Log($"[CyberRush] Round over: {(victory ? "Victory" : "Defeat")}, score {m_Session.Score}" +
                      $"{(m_Session.NewBest ? " (new best)" : "")}, wave {m_Session.Wave}, {m_Session.Kills} kills, " +
                      $"{m_Session.Misses} leaks, best combo {m_Session.BestCombo}");
        }

        public void Pause()
        {
            if (m_State != UiState.Playing)
                return;
            m_State = UiState.Paused;
            Time.timeScale = 1f;
            m_HitstopActive = false;
            SetArabic(m_PauseBody, $"النقاط: {m_Session.Score}   الموجة: {m_Session.Wave}/{CyberRushRules.FinalWave}   الصحة: {m_Session.Health}");
            PlaceInFront(m_PauseMenu);
            Debug.Log($"[CyberRush] Paused at score {m_Session.Score}");
        }

        public void Resume()
        {
            if (m_State != UiState.Paused)
                return;
            m_State = UiState.Playing;
            M3Fade.Hide(m_PauseMenu.gameObject);
            if (!m_HitstopActive)
                Time.timeScale = m_Session.OverdriveActive ? CyberRushRules.OverdriveTimeScale : 1f;
        }

        void Restart()
        {
            M3Fade.Hide(m_PauseMenu.gameObject);
            M3Fade.Hide(m_Results.gameObject);
            StartRound();
            Debug.Log("[CyberRush] Restarted");
        }

        void QuitToMenu()
        {
            Time.timeScale = 1f;
            m_HitstopActive = false;
            if (ReferenceEquals(PinchRouter.Handler, this))
                PinchRouter.Clear();
            M3Fade.Hide(m_Hud.gameObject);
            M3Fade.Hide(m_PauseMenu.gameObject);
            M3Fade.Hide(m_Results.gameObject);
            ClearArena();
            ShowMenu();
            Debug.Log("[CyberRush] Back to the menu");
        }

        // Back to the app library: DemoManager unloads this scene and restores Core; everything the
        // game made in the scene goes with it.
        public void ExitToLibrary()
        {
            Time.timeScale = 1f;
            m_HitstopActive = false;
            Debug.Log("[CyberRush] Leaving to the app library");
            if (m_Core != null && m_Core.Demos != null)
                m_Core.Demos.ExitToLobby();
        }

        // ---- Shooting and scoring ---------------------------------------------------------------

        void UpdateGaze(float dt)
        {
            var gaze = m_Core.Gaze;
            var target = gaze != null ? TargetUnder(gaze.Target) : null;
            if (target != null && target.IsAlive)
            {
                if (ReferenceEquals(target, m_DwellTarget))
                    m_Dwell += dt;
                else
                {
                    m_DwellTarget = target;
                    m_Dwell = 0f;
                }
                if (m_Dwell >= CyberRushRules.DwellSeconds && Time.unscaledTime >= m_NextFire)
                    FireAt(target);
            }
            else
            {
                m_DwellTarget = null;
                m_Dwell = 0f;
            }
        }

        static CyberRushTarget TargetUnder(GameObject point)
        {
            if (point == null)
                return null;
            var direct = point.GetComponent<CyberRushTarget>();
            return direct != null ? direct : point.GetComponentInParent<CyberRushTarget>();
        }

        // A tap or click on a target through GazePointer (IPointerClickHandler on CyberRushTarget).
        public void OnTargetClicked(CyberRushTarget target)
        {
            if (m_State == UiState.Playing)
                FireAt(target);
        }

        void FireAt(CyberRushTarget target)
        {
            if (m_State != UiState.Playing || target == null || !target.IsAlive || m_Session == null ||
                m_Session.Outcome != CyberRushOutcome.Playing)
                return;
            m_NextFire = Time.unscaledTime + CyberRushRules.FireLockoutSeconds;
            m_Dwell = 0f;
            Play(m_ShotSound, 0.4f, 0.92f + Mathf.Min(0.35f, m_Session.Combo * 0.012f));
            Burst(target.transform.position, CyberRushRules.TargetColor(target.Kind), 5, 0.2f, 0.012f);
            Shake(0.003f);
            if (!target.TakeDamage(1))
                return;
            ResolveKill(target, false);
        }

        // A target was destroyed: score it, light it up, and start a chain reaction for an explosive.
        void ResolveKill(CyberRushTarget target, bool chain)
        {
            var kind = target.Kind;
            var position = target.transform.position;
            var color = CyberRushRules.TargetColor(kind);
            var points = m_Session.Hit(kind, chain);
            var combo = m_Session.Combo;
            RemoveTarget(target);
            var big = kind == CyberRushTargetKind.Boss || kind == CyberRushTargetKind.Explosive;
            Burst(position, color, kind == CyberRushTargetKind.Boss ? 46 : big ? 22 : 12, big ? 0.6f : 0.35f, big ? 0.03f : 0.018f);
            Shake(kind == CyberRushTargetKind.Boss ? 0.02f : big ? 0.01f : 0.006f);
            Hitstop(big ? 0.06f : CyberRushRules.HitstopSeconds);
            if (kind == CyberRushTargetKind.Boss)
            {
                Play(m_ExplosionSound, 0.85f, 0.7f);
                Callout($"الزعيم سقط! +{points}", M3Theme.Warning);
            }
            else
            {
                Play(m_ExplosionSound, kind == CyberRushTargetKind.Explosive ? 0.55f : 0.45f, 0.9f + (combo % 5) * 0.04f);
            }
            if (combo == 4 || combo == 10 || combo == 20)
            {
                Play(m_ComboSound, 0.6f, 1f + (combo >= 20 ? 0.25f : combo >= 10 ? 0.12f : 0f));
                Callout($"COMBO x{CyberRushRules.Multiplier(combo)}!", CyberRushRules.ComboColor(combo, false));
            }
            if (kind == CyberRushTargetKind.Explosive)
                Chain(position, 1);
        }

        // Chain reaction: an exploding core damages every target inside ChainRadius; a core killed by
        // the blast explodes in turn, up to a few hops.
        void Chain(Vector3 worldOrigin, int depth)
        {
            if (depth > 4 || m_Arena == null || m_Targets.Count == 0)
                return;
            var origin = m_Arena.InverseTransformPoint(worldOrigin);
            var positions = new List<Vector3>(m_Targets.Count);
            for (var i = 0; i < m_Targets.Count; i++)
                positions.Add(m_Targets[i] != null && m_Targets[i].IsAlive ? m_Targets[i].LocalPosition : new Vector3(999f, 999f, 999f));
            var hits = CyberRushRules.ChainTargets(origin, positions);
            var chained = new List<CyberRushTarget>();
            for (var i = 0; i < hits.Count; i++)
            {
                var candidate = m_Targets[hits[i]];
                if (candidate != null && candidate.IsAlive)
                    chained.Add(candidate);
            }
            if (chained.Count == 0)
                return;
            if (depth == 1)
                Callout("انفجار متسلسل!", M3Theme.Primary);
            for (var i = 0; i < chained.Count; i++)
            {
                var candidate = chained[i];
                if (candidate == null || !candidate.IsAlive)
                    continue;
                var candidateKind = candidate.Kind;
                var candidatePosition = candidate.transform.position;
                Burst(candidatePosition, CyberRushRules.TargetColor(candidateKind), 8, 0.3f, 0.016f);
                if (!candidate.TakeDamage(CyberRushRules.ChainDamage))
                    continue;
                m_Session.Hit(candidateKind, true);
                Play(m_ExplosionSound, 0.4f, 1.1f);
                RemoveTarget(candidate);
                if (candidateKind == CyberRushTargetKind.Explosive)
                    Chain(candidatePosition, depth + 1);
            }
        }

        // A target reached the player: health damage, the combo resets, the meter drops.
        public void OnTargetReached(CyberRushTarget target)
        {
            if (m_State != UiState.Playing || target == null || !target.IsAlive || m_Session == null)
                return;
            var kind = target.Kind;
            var position = target.transform.position;
            var damage = m_Session.Leak(kind);
            Burst(position, M3Theme.Error, 16, 0.4f, 0.02f);
            Shake(kind == CyberRushTargetKind.Boss ? 0.03f : 0.012f);
            Hitstop(0.045f);
            Play(m_ExplosionSound, 0.5f, 0.55f);
            Callout($"-{damage} صحة", M3Theme.Error);
            RemoveTarget(target);
            if (m_Session.Outcome == CyberRushOutcome.Defeat)
                EndRound();
        }

        public void ActivateOverdrive()
        {
            if (m_State != UiState.Playing || m_Session == null || !m_Session.ActivateOverdrive())
                return;
            Play(m_OverdriveSound, 0.8f);
            Callout("OVERDRIVE!", M3Theme.Warning);
            Shake(0.015f);
            Debug.Log("[CyberRush] Overdrive activated");
        }

        void RemoveTarget(CyberRushTarget target)
        {
            if (target == null)
                return;
            m_Targets.Remove(target);
            if (ReferenceEquals(m_DwellTarget, target))
            {
                m_DwellTarget = null;
                m_Dwell = 0f;
            }
            Destroy(target.gameObject);
        }

        // ---- Feel: time, shake, light, particles, sound -----------------------------------------

        void Hitstop(float seconds)
        {
            if (m_Session == null || m_Session.OverdriveActive)
                return;
            m_HitstopUntil = Mathf.Max(m_HitstopUntil, Time.unscaledTime + seconds);
            m_HitstopActive = true;
            Time.timeScale = CyberRushRules.HitstopTimeScale;
        }

        void UpdateHitstop()
        {
            if (!m_HitstopActive)
                return;
            if (Time.unscaledTime < m_HitstopUntil)
                return;
            m_HitstopActive = false;
            if (m_State == UiState.Playing && m_Session != null)
                Time.timeScale = m_Session.OverdriveActive ? CyberRushRules.OverdriveTimeScale : 1f;
        }

        void UpdateEnvironment()
        {
            m_ShakeStrength = Mathf.MoveTowards(m_ShakeStrength, 0f, Time.unscaledDeltaTime * 0.05f);
            if (m_Arena != null)
                m_Arena.localPosition = m_ShakeStrength > 0f ? Random.insideUnitSphere * m_ShakeStrength : Vector3.zero;
            if (m_ComboLight != null)
            {
                m_ComboLight.color = CyberRushRules.ComboColor(m_Session.Combo, m_Session.OverdriveActive);
                var pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 6f);
                m_ComboLight.intensity = (m_Session.OverdriveActive ? 6.5f : Mathf.Lerp(2f, 4.2f, m_Session.OverdriveFraction)) * pulse;
            }
            UpdateHud();
        }

        void UpdateHud()
        {
            SetArabic(m_ScoreText, "النقاط " + m_Session.Score);
            SetArabic(m_WaveText, "الموجة " + m_Session.Wave + "/" + CyberRushRules.FinalWave);
            SetArabic(m_ComboText, "x" + m_Session.Multiplier + "  سلسلة " + m_Session.Combo);
            m_ComboText.color = CyberRushRules.ComboColor(m_Session.Combo, m_Session.OverdriveActive);
            var health = m_Session.HealthFraction;
            SetBar(m_HpFill, k_BarWidth, health);
            m_HpFill.color = health > 0.5f ? M3Theme.Connected : health > 0.25f ? M3Theme.Warning : M3Theme.Error;
            SetArabic(m_OverdriveLabel, m_Session.OverdriveActive ? "تسارع!" : "التسارع");
            SetBar(m_OverdriveFill, k_BarWidth, m_Session.OverdriveFraction);
            m_OverdriveFill.color = m_Session.OverdriveActive ? Color.white : m_Session.CanActivateOverdrive ? M3Theme.Warning : M3Theme.Primary;
            if (m_OverdriveButton != null)
            {
                m_OverdriveButton.Interactable = m_Session.CanActivateOverdrive;
                m_OverdriveButton.Selected = m_Session.OverdriveActive;
                SetArabic(m_OverdriveButton.Label, m_Session.OverdriveActive ? "يعمل" : "تفعيل");
            }
            if (m_Callout != null && m_Callout.text.Length > 0 && Time.unscaledTime > m_CalloutUntil)
                m_Callout.text = "";
        }

        // A bar fill anchored in the middle of its background: the width follows the fraction from the left.
        static void SetBar(Image fill, float width, float fraction)
        {
            if (fill == null)
                return;
            var clamped = Mathf.Clamp01(fraction);
            var rect = fill.rectTransform;
            rect.sizeDelta = new Vector2(Mathf.Max(0f, width * clamped), rect.sizeDelta.y);
            rect.anchoredPosition = new Vector2(-width / 2f + width * clamped / 2f, 0f);
        }

        void Shake(float strength) => m_ShakeStrength = Mathf.Max(m_ShakeStrength, strength);

        void Callout(string text, Color color)
        {
            if (m_Callout == null)
                return;
            SetArabic(m_Callout, text);
            m_Callout.color = color;
            m_CalloutUntil = Time.unscaledTime + 0.9f;
        }

        static void SetArabic(TMP_Text text, string value)
        {
            if (text == null)
                return;
            var rtl = ArabicText.ContainsArabic(value);
            text.isRightToLeftText = rtl;
            text.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            text.text = rtl ? ArabicText.Shape(value) : value;
        }

        void EnsureMaterials()
        {
            if (m_OrbMaterial == null)
                m_OrbMaterial = RuntimeMaterial("CyberRush Orb");
            if (m_HaloMaterial == null)
                m_HaloMaterial = RuntimeMaterial("CyberRush Halo");
            if (m_ImpactMaterial == null)
                m_ImpactMaterial = m_HaloMaterial;
        }

        Material RuntimeMaterial(string name)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("UI/Default");
            var material = new Material(shader) { name = name };
            m_RuntimeMaterials.Add(material);
            return material;
        }

        void BuildSounds()
        {
            m_Audio = gameObject.AddComponent<AudioSource>();
            m_Audio.playOnAwake = false;
            m_Audio.spatialBlend = 0f;
            m_ShotSound = Keep(CyberRushSounds.Shot());
            m_ExplosionSound = Keep(CyberRushSounds.Explosion());
            m_ComboSound = Keep(CyberRushSounds.ComboUp());
            m_BossAlertSound = Keep(CyberRushSounds.BossAlert());
            m_OverdriveSound = Keep(CyberRushSounds.Overdrive());
            m_VictorySound = Keep(CyberRushSounds.Victory());
            m_DefeatSound = Keep(CyberRushSounds.Defeat());
        }

        AudioClip Keep(AudioClip clip)
        {
            m_Clips.Add(clip);
            return clip;
        }

        void Play(AudioClip clip, float volume, float pitch = 1f)
        {
            if (clip == null || m_Audio == null)
                return;
            m_Audio.pitch = pitch;
            m_Audio.PlayOneShot(clip, volume);
        }

        void BuildEffects()
        {
            var particles = new GameObject("CyberRush Particles");
            particles.transform.SetParent(transform, false);
            m_Particles = particles.AddComponent<ParticleSystem>();
            var main = m_Particles.main;
            main.duration = 1f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = 0.4f;
            main.startSpeed = 0.4f;
            main.startSize = 0.025f;
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = m_Particles.emission;
            emission.enabled = false;
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            if (m_ImpactMaterial != null)
                renderer.sharedMaterial = m_ImpactMaterial;
            m_Particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void Burst(Vector3 position, Color color, int count, float speed, float size)
        {
            if (m_Particles == null)
                return;
            if (!m_Particles.isPlaying)
                m_Particles.Play();
            for (var i = 0; i < count; i++)
            {
                var emit = new ParticleSystem.EmitParams
                {
                    position = position,
                    velocity = Random.onUnitSphere * Random.Range(speed * 0.5f, speed * 1.5f),
                    startColor = color,
                    startSize = Random.Range(size * 0.6f, size * 1.5f),
                    startLifetime = Random.Range(0.25f, 0.55f),
                };
                m_Particles.Emit(emit, 1);
            }
        }

        Light BuildComboLight(Transform parent)
        {
            var go = new GameObject("Combo Light");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.3f, 1f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 9f;
            light.intensity = 2.5f;
            light.color = CyberRushRules.ComboColor(0, false);
            light.shadows = LightShadows.None;
            return light;
        }

        // ---- Menus and HUD ----------------------------------------------------------------------

        int BestFor(CyberRushDifficulty difficulty) => CyberRushRules.IsInsane(difficulty) ? m_BestInsane : m_BestNormal;

        void SetBest(CyberRushDifficulty difficulty, int best)
        {
            if (CyberRushRules.IsInsane(difficulty))
                m_BestInsane = best;
            else
                m_BestNormal = best;
        }

        void ShowMenu()
        {
            m_State = UiState.Menu;
            Time.timeScale = 1f;
            RefreshMenu();
            PlaceInFront(m_Menu);
        }

        void RefreshMenu()
        {
            SetArabic(m_MenuBody, "أكشن نيون في الفضاء المحيط بك. انظر إلى الهدف لتصوّب عليه، أو انقر/المس أو اضغط بزر اليد لإطلاق النار.");
            SetArabic(m_MenuBest, "أعلى رقم — عادي: " + m_BestNormal + "  |  جنون: " + m_BestInsane);
            if (m_NormalButton != null)
                m_NormalButton.Selected = m_Difficulty == CyberRushDifficulty.Normal;
            if (m_InsaneButton != null)
                m_InsaneButton.Selected = m_Difficulty == CyberRushDifficulty.Insane;
        }

        public void SelectDifficulty(CyberRushDifficulty difficulty)
        {
            m_Difficulty = difficulty;
            RefreshMenu();
            Debug.Log($"[CyberRush] Difficulty {difficulty}");
        }

        void BuildMenu()
        {
            m_Menu = Dialog("CyberRush Menu", transform, new Vector2(580f, 440f), k_MenuDistance, "Qadronix Cyber Rush XR",
                out _, out m_MenuBody, 136f, 46f);
            m_MenuBody.color = M3Theme.OnSurfaceVariant;
            m_MenuBest = M3.Text("Best", m_Menu, "", M3Theme.Type.TitleMedium, new Vector2(0f, 96f), new Vector2(480f, 26f), M3Theme.Primary);
            m_NormalButton = M3.Button("Normal", m_Menu, "عادي", M3Button.Variant.Tonal, new Vector2(-95f, 46f),
                () => SelectDifficulty(CyberRushDifficulty.Normal), width: 170f);
            m_InsaneButton = M3.Button("Insane", m_Menu, "جنون", M3Button.Variant.Tonal, new Vector2(95f, 46f),
                () => SelectDifficulty(CyberRushDifficulty.Insane), width: 170f);
            M3.Button("Start", m_Menu, "ابدأ اللعب", M3Button.Variant.Filled, new Vector2(0f, -14f), StartRound, "bolt", 260f);
            M3.Button("Exit", m_Menu, "خروج", M3Button.Variant.Text, new Vector2(0f, -68f), ExitToLibrary, "apps", 220f);
            M3.Text("Hint", m_Menu, "التحكم: النظر + التثبيت، أو النقر/اللمس على الهدف، أو يد التحكم.", M3Theme.Type.BodyMedium,
                new Vector2(0f, -128f), new Vector2(520f, 44f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Top);
        }

        void BuildPauseMenu()
        {
            m_PauseMenu = Dialog("CyberRush Pause", transform, new Vector2(580f, 250f), k_MenuDistance, "إيقاف مؤقت",
                out _, out m_PauseBody, 20f, 44f);
            DialogActions(m_PauseMenu, -70f,
                ("خروج للمكتبة", M3Button.Variant.Text, "apps", ExitToLibrary),
                ("إعادة المحاولة", M3Button.Variant.Tonal, "restart_alt", Restart),
                ("استئناف", M3Button.Variant.Filled, "play_arrow", Resume));
            m_PauseMenu.gameObject.SetActive(false);
        }

        void BuildResults()
        {
            m_Results = Dialog("CyberRush Results", transform, new Vector2(580f, 340f), k_MenuDistance, "انتصار!",
                out m_ResultsTitle, out m_ResultsBody, 44f, 110f);
            DialogActions(m_Results, -110f,
                ("المكتبة", M3Button.Variant.Text, "apps", ExitToLibrary),
                ("القائمة", M3Button.Variant.Tonal, "home", QuitToMenu),
                ("إعادة اللعب", M3Button.Variant.Filled, "replay", StartRound));
            m_Results.gameObject.SetActive(false);
        }

        // The in-game HUD: score, wave, combo, health bar, Overdrive bar and button, pause and library
        // buttons, and a callout line. Its buttons are the only things a pinch clicks during a round.
        void BuildHud()
        {
            m_Hud = M3.Canvas("CyberRush HUD", transform, new Vector2(600f, 200f), k_HudDistance);
            m_Hud.gameObject.AddComponent<GazeCanvas>();
            m_ScoreText = M3.Text("Score", m_Hud, "", M3Theme.Type.HeadlineSmall, new Vector2(-140f, 74f), new Vector2(250f, 32f));
            m_ScoreText.textWrappingMode = TextWrappingModes.NoWrap;
            m_WaveText = M3.Text("Wave", m_Hud, "", M3Theme.Type.TitleLarge, new Vector2(60f, 74f), new Vector2(170f, 32f));
            m_WaveText.textWrappingMode = TextWrappingModes.NoWrap;
            M3.IconButton("Library", m_Hud, "apps", M3Button.Variant.Text, new Vector2(190f, 74f), ExitToLibrary, 40f);
            M3.IconButton("Pause", m_Hud, "pause", M3Button.Variant.Tonal, new Vector2(250f, 74f), Pause, 40f);
            m_ComboText = M3.Text("Combo", m_Hud, "", M3Theme.Type.TitleMedium, new Vector2(-140f, 42f), new Vector2(250f, 26f));
            m_ComboText.textWrappingMode = TextWrappingModes.NoWrap;

            M3.Text("Health Label", m_Hud, "الصحة", M3Theme.Type.BodyMedium, new Vector2(-245f, 8f), new Vector2(100f, 24f), M3Theme.OnSurfaceVariant);
            var hpBar = M3.Surface("Health Bar", m_Hud, new Vector2(-30f, 8f), new Vector2(k_BarWidth, 14f), M3Theme.SurfaceContainerHighest, M3Theme.k_ShapeFull);
            m_HpFill = M3.Surface("Health Fill", hpBar.rectTransform, Vector2.zero, new Vector2(k_BarWidth, 14f), M3Theme.Connected, M3Theme.k_ShapeFull);

            m_OverdriveLabel = M3.Text("Overdrive Label", m_Hud, "التسارع", M3Theme.Type.BodyMedium, new Vector2(-245f, -24f), new Vector2(100f, 24f), M3Theme.OnSurfaceVariant);
            var overdriveBar = M3.Surface("Overdrive Bar", m_Hud, new Vector2(-30f, -24f), new Vector2(k_BarWidth, 12f), M3Theme.SurfaceContainerHighest, M3Theme.k_ShapeFull);
            m_OverdriveFill = M3.Surface("Overdrive Fill", overdriveBar.rectTransform, Vector2.zero, new Vector2(k_BarWidth, 12f), M3Theme.Primary, M3Theme.k_ShapeFull);
            m_OverdriveButton = M3.Button("Overdrive", m_Hud, "تفعيل", M3Button.Variant.Tonal, new Vector2(205f, -24f), ActivateOverdrive, "bolt", 130f);

            m_Callout = M3.Text("Callout", m_Hud, "", M3Theme.Type.TitleLarge, new Vector2(0f, -66f), new Vector2(560f, 36f));
            m_Callout.textWrappingMode = TextWrappingModes.NoWrap;
            m_Hud.gameObject.SetActive(false);
        }

        // A Material dialog k_MenuDistance away, with a headline and a body text area; sizes in dp.
        static RectTransform Dialog(string name, Transform parent, Vector2 size, float distance, string title,
            out TMP_Text titleText, out TMP_Text body, float bodyY, float bodyHeight)
        {
            const float padding = 24f;
            var panel = WorldUi.Panel(name, parent, size, distance, M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeDialog);
            var width = size.x - 2f * padding;
            titleText = M3.Text("Headline", panel, title, M3Theme.Type.HeadlineSmall, new Vector2(0f, size.y / 2f - padding - 16f), new Vector2(width, 32f));
            body = M3.Text("Body", panel, "", M3Theme.Type.BodyMedium, new Vector2(0f, bodyY), new Vector2(width, bodyHeight),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Top);
            return panel;
        }

        // A dialog's buttons in a row from the right, the last given rightmost, 8 dp apart.
        static M3Button[] DialogActions(RectTransform dialog, float y,
            params (string label, M3Button.Variant variant, string icon, UnityEngine.Events.UnityAction onClick)[] actions)
        {
            var buttons = new M3Button[actions.Length];
            var right = dialog.sizeDelta.x / 2f - 24f;
            for (var i = actions.Length - 1; i >= 0; i--)
            {
                var (label, variant, icon, onClick) = actions[i];
                var width = Mathf.Max(M3.ButtonWidth(label, icon), 96f);
                buttons[i] = M3.Button(label, dialog, label, variant, new Vector2(right - width / 2f, y), onClick, icon, width);
                right -= width + 8f;
            }
            return buttons;
        }

        // Ahead of the head, a little below the eyes, turned to face it.
        void PlaceInFront(RectTransform panel)
        {
            var head = m_Core.Head;
            var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            var yaw = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized) : Quaternion.identity;
            var position = head.position + yaw * Quaternion.Euler(8f, 0f, 0f) * Vector3.forward * k_MenuDistance;
            panel.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up));
            M3Fade.Show(panel.gameObject);
        }

        void ClearArena()
        {
            foreach (var target in m_Targets)
            {
                if (target != null)
                    Destroy(target.gameObject);
            }
            m_Targets.Clear();
            if (m_Hud != null)
            {
                m_Hud.SetParent(transform, false);
                m_Hud.gameObject.SetActive(false);
            }
            if (m_Arena != null)
                Destroy(m_Arena.gameObject);
            m_Arena = null;
            m_ComboLight = null;
            m_DwellTarget = null;
            m_Dwell = 0f;
            if (m_Particles != null)
                m_Particles.Clear();
        }
    }
}
