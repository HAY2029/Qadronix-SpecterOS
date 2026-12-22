using UnityEngine;
using UnityEngine.EventSystems;

namespace CardboardXR.Demos
{
    // One incoming neon target of Qadronix Cyber Rush XR. It flies from the arena's rim straight
    // toward the player; a gaze dwell, a hand pinch or a tap/click on it (IPointerClickHandler, which
    // GazePointer calls for a trigger click) fires at it. Its look follows its kind, coloured through
    // a property block over the shared materials, with a flash and a scale punch when hit.
    public class CyberRushTarget : MonoBehaviour, IPointerClickHandler
    {
        static readonly int k_BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int k_Color = Shader.PropertyToID("_Color");

        public CyberRushTargetKind Kind { get; private set; }
        public int Health { get; private set; }
        public int MaxHealth { get; private set; }
        public bool IsAlive { get; private set; } = true;
        public float Radius { get; private set; }
        public Vector3 LocalPosition => transform.localPosition;

        CyberRushDemo m_Owner;
        Vector3 m_Direction;
        float m_Speed;
        float m_Reach;
        Renderer m_Core;
        Renderer m_Halo;
        MaterialPropertyBlock m_Block;
        float m_Flash;
        float m_Punch;
        float m_Phase;

        public void Initialize(CyberRushDemo owner, CyberRushTargetKind kind, int health, Vector3 start, float speed, float reach, float radius,
            Renderer core, Renderer halo)
        {
            m_Owner = owner;
            Kind = kind;
            Health = health;
            MaxHealth = health;
            m_Speed = speed;
            m_Reach = reach;
            Radius = radius;
            m_Core = core;
            m_Halo = halo;
            m_Block = new MaterialPropertyBlock();
            m_Phase = start.x * 3.1f + start.y * 5.3f;
            transform.localPosition = start;
            m_Direction = (-start).sqrMagnitude > 1e-4f ? (-start).normalized : Vector3.back;
            UpdateVisuals();
        }

        void Update()
        {
            var dt = Time.deltaTime;
            transform.localPosition += m_Direction * (m_Speed * dt);
            if (Kind == CyberRushTargetKind.Armored || Kind == CyberRushTargetKind.Boss)
                transform.Rotate(Vector3.forward, (Kind == CyberRushTargetKind.Boss ? 50f : 90f) * dt, Space.Self);
            m_Flash = Mathf.MoveTowards(m_Flash, 0f, dt * 6f);
            m_Punch = Mathf.MoveTowards(m_Punch, 0f, dt * 7f);
            UpdateVisuals();
            if (IsAlive && transform.localPosition.magnitude <= m_Reach)
            {
                if (m_Owner != null)
                    m_Owner.OnTargetReached(this);
            }
        }

        // One shot: true when this hit destroyed the target.
        public bool TakeDamage(int amount)
        {
            if (!IsAlive)
                return true;
            Health -= amount;
            m_Flash = 1f;
            m_Punch = 1f;
            if (Health > 0)
                return false;
            IsAlive = false;
            return true;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (m_Owner != null && IsAlive)
                m_Owner.OnTargetClicked(this);
        }

        void UpdateVisuals()
        {
            var color = CyberRushRules.TargetColor(Kind);
            if (Kind == CyberRushTargetKind.Explosive)
            {
                // Exploding cores pulse so they stand out in a crowd.
                var pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 9f + m_Phase);
                color *= pulse;
                color.a = 1f;
            }
            var core = Color.Lerp(color, Color.white, m_Flash);
            var halo = Color.Lerp(color, Color.white, m_Flash) * (0.35f + 0.35f * m_Flash);
            halo.a = 1f;
            SetColor(m_Core, core);
            SetColor(m_Halo, halo);
            transform.localScale = Vector3.one * (1f + 0.28f * m_Punch);
        }

        void SetColor(Renderer renderer, Color color)
        {
            if (renderer == null)
                return;
            renderer.GetPropertyBlock(m_Block);
            m_Block.SetColor(k_BaseColor, color);
            m_Block.SetColor(k_Color, color);
            renderer.SetPropertyBlock(m_Block);
        }
    }
}
