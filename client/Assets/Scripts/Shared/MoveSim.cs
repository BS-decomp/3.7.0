// MoveSim — клиентская математика движения UFPS, перенесённая 1:1.
//
// Источник истины: client/Assets/Scripts/Assembly-CSharp/vp_FPController.cs
// (далее vp_FPController.cs), PlayerInput.cs, PlayerWeapons.cs и префаб
// client/Assets/Resources/player/Player.prefab. У каждой константы ниже стоит
// ссылка file:line — при расхождении между этим файлом и клиентом прав клиент.
//
// Файл компилируется в двух местах:
//   * сервер  — server/VlalStrike.Server.csproj (<Compile Include="..\shared\MoveSim.cs" />);
//   * клиент  — побайтовая копия client/Assets/Scripts/Shared/MoveSim.cs,
//               сверяется по sha256 (tools/sync-shared.sh, тест "shared: ...").
// Правится только shared/MoveSim.cs, копия генерируется скриптом.
//
// Запрещено: UnityEngine, аллокации, свои формулы и «примерно такие» числа.
// Разрешено: System, System.Numerics (профиль клиента — .NET 4.x / Unity 2021.3).
//
// Порядок кадра взят из vp_FPController.FixedUpdate (vp_FPController.cs:259-268):
//   UpdateMotor -> UpdateJump -> UpdateForces -> FixedMove -> UpdateCollisions,
// а фронт прыжка — из PlayerInput.UpdateJump (PlayerInput.cs:261-288),
// который выполняется в Update, то есть до ближайшего FixedUpdate.

using System;
using System.Numerics;

namespace VlalStrike.Shared
{
    /// <summary>
    /// Все числа мотора. Значения по умолчанию собирает <see cref="CreateDefault"/>
    /// — они сняты с клиента, не придуманы. Поля не readonly, чтобы тесты и
    /// будущие режимы (зомби, вода) могли менять отдельные параметры.
    /// </summary>
    public struct MoveConfig
    {
        /// <summary>FPS из vp_Component.cs:43 (ObscuredFloat FPS = 60f).</summary>
        public const float Fps = 60f;

        /// <summary>Фиксированный шаг клиента: TimeManager.asset:6 (m_FixedTimestep 0.02).</summary>
        public const float FixedStep = 0.02f;

        /// <summary>Скин капсулы: Player.prefab:85 (m_SkinWidth 0.08).</summary>
        public const float SkinWidth = 0.08f;

        /// <summary>Допуск заземления: vp_FPController.cs:454 (m_SkinWidth + 0.001).</summary>
        public const float GroundTolerance = SkinWidth + 0.001f;

        /// <summary>PlayerSpeed: PlayerInput.cs:12 (0.18f); зомби 0.2 — NetClient.cs:1032.</summary>
        public float PlayerSpeed;

        /// <summary>MotorDamping: Player.prefab:118 (0.17).</summary>
        public float MotorDamping;

        /// <summary>MotorBackwardsSpeed: Player.prefab:119 (0.9).</summary>
        public float MotorBackwardsSpeed;

        /// <summary>MotorAirSpeed: Player.prefab:120 (0.35).</summary>
        public float MotorAirSpeed;

        /// <summary>MotorSlopeSpeedUp: Player.prefab:126 (1) — vp_FPController.cs:559-566.</summary>
        public float MotorSlopeSpeedUp;

        /// <summary>MotorSlopeSpeedDown: Player.prefab:127 (1) — vp_FPController.cs:546-556.</summary>
        public float MotorSlopeSpeedDown;

        /// <summary>MotorJumpForce: Player.prefab:129 (0.15).</summary>
        public float MotorJumpForce;

        /// <summary>MotorJumpForceDamping: Player.prefab:130 (0.1) — шаг давит Ty /= 1.1.</summary>
        public float MotorJumpForceDamping;

        /// <summary>MotorJumpForceHold: Player.prefab:131 (0).</summary>
        public float MotorJumpForceHold;

        /// <summary>MotorJumpForceHoldDamping: Player.prefab:132 (0).</summary>
        public float MotorJumpForceHoldDamping;

        /// <summary>PhysicsGravityModifier: Player.prefab:135 (0.2, ObscuredFloat).</summary>
        public float PhysicsGravityModifier;

        /// <summary>Physics.gravity.y: ProjectSettings/DynamicsManager.asset:6 (-9.81).</summary>
        public float GravityY;

        /// <summary>Радиус капсулы: vp_FPController.cs:219 (radius = 0.375).</summary>
        public float Radius;

        /// <summary>Высота капсулы: Player.prefab:81 (m_Height 1.49).</summary>
        public float Height;

        /// <summary>Шаг вверх: Player.prefab:84 (m_StepOffset 0.3).</summary>
        public float StepOffset;

        /// <summary>Предел склона: Player.prefab:83 (m_SlopeLimit 45).</summary>
        public float SlopeLimit;

        /// <summary>Значения клиентского префаба и кода, без правок.</summary>
        public static MoveConfig CreateDefault()
        {
            MoveConfig c = default;
            c.PlayerSpeed = 0.18f;            // PlayerInput.cs:12
            c.MotorDamping = 0.17f;           // Player.prefab:118
            c.MotorBackwardsSpeed = 0.9f;     // Player.prefab:119
            c.MotorAirSpeed = 0.35f;          // Player.prefab:120
            c.MotorSlopeSpeedUp = 1f;         // Player.prefab:126
            c.MotorSlopeSpeedDown = 1f;       // Player.prefab:127
            c.MotorJumpForce = 0.15f;         // Player.prefab:129
            c.MotorJumpForceDamping = 0.1f;   // Player.prefab:130
            c.MotorJumpForceHold = 0f;        // Player.prefab:131
            c.MotorJumpForceHoldDamping = 0f; // Player.prefab:132
            c.PhysicsGravityModifier = 0.2f;  // Player.prefab:135
            c.GravityY = -9.81f;              // DynamicsManager.asset:6
            c.Radius = 0.375f;                // vp_FPController.cs:219
            c.Height = 1.49f;                 // Player.prefab:81
            c.StepOffset = 0.3f;              // Player.prefab:84
            c.SlopeLimit = 45f;               // Player.prefab:83
            return c;
        }
    }

    /// <summary>Кнопки кадра — те же биты, что шлёт клиент (NetPlayers.cs:213-228).</summary>
    [Flags]
    public enum MoveButtons
    {
        None = 0,
        Jump = 1,
        Fire = 2,
        Reload = 4,
        Scope = 8,
    }

    /// <summary>Один шаг ввода. MoveX/MoveZ — сырые оси клиента (MoveAxis).</summary>
    public struct MoveInput
    {
        /// <summary>Горизонтальная ось (MoveAxis.x), стрейф.</summary>
        public float MoveX;

        /// <summary>Вертикальная ось (MoveAxis.y), вперёд/назад: NetPlayers.cs:209.</summary>
        public float MoveZ;

        public MoveButtons Buttons;

        /// <summary>Градусы, как FPCamera.Yaw (vp_FPCamera.cs:145-152).</summary>
        public float Yaw;

        /// <summary>Градусы, как FPCamera.Pitch; положительный — вниз (vp_FPCamera.cs:166-178).</summary>
        public float Pitch;

        /// <summary>Шаг симуляции, с. Клиент всегда 0.02 (TimeManager.asset:6).</summary>
        public float Dt;
    }

    /// <summary>
    /// Состояние мотора — поля клиента под своими именами
    /// (vp_FPController.cs:50-100), плюс последний ground hit.
    /// </summary>
    public struct MoveState
    {
        /// <summary>Низ капсулы (transform.position клиента).</summary>
        public Vector3 Position;

        /// <summary>m_MotorThrottle: «тяга» в единицах Delta, не м/с.</summary>
        public Vector3 Throttle;

        /// <summary>m_FallSpeed: вертикальная тяга в единицах Delta.</summary>
        public float FallSpeed;

        /// <summary>m_LastFallSpeed.</summary>
        public float LastFallSpeed;

        /// <summary>m_HighestFallSpeed (для FallImpact при приземлении).</summary>
        public float HighestFallSpeed;

        /// <summary>m_FallImpact: 0 - m_HighestFallSpeed (vp_FPController.cs:496).</summary>
        public float FallImpact;

        /// <summary>m_MotorJumpForceAcc.</summary>
        public float JumpForceAcc;

        /// <summary>m_Grounded: результат SphereCast после Move (vp_FPController.cs:454-455).</summary>
        public bool Grounded;

        /// <summary>
        /// m_MotorJumpDone (vp_FPController.cs:693): true — кнопку отпускали после
        /// последнего прыжка, значит прыжок разрешён. Стартовое значение в клиенте true.
        /// </summary>
        public bool JumpDone;

        /// <summary>Кнопка прыжка на прошлом шаге (фронт, а не удержание).</summary>
        public bool WasJumpHeld;

        /// <summary>m_LastGroundHit.transform != null на прошлом шаге.</summary>
        public bool HadGround;

        /// <summary>Прошлый шаг был на лестнице (нужно, чтобы поймать вход -> Stop()).</summary>
        public bool OnLadder;

        /// <summary>Нормаль последней найденной земли (m_GroundHit.normal).</summary>
        public Vector3 GroundNormal;

        /// <summary>GroundAngle последней земли, градусы (vp_FPController.cs:187-193).</summary>
        public float GroundAngle;

        /// <summary>Новый игрок: всё в нулях, как после Awake, но прыжок разрешён.</summary>
        public static MoveState Create(Vector3 position)
        {
            MoveState s = default;
            s.Position = position;
            s.JumpDone = true;        // vp_FPController.cs:72: m_MotorJumpDone = true
            s.GroundNormal = Vector3.UnitY;
            return s;
        }
    }

    /// <summary>Результат перемещения капсулы в мир.</summary>
    public readonly struct MoveResult
    {
        /// <summary>Фактическая позиция низа капсулы после коллизии.</summary>
        public readonly Vector3 Position;

        /// <summary>Мир считает, что игрок на земле. MoveSim это поле не читает.</summary>
        public readonly bool Grounded;

        public MoveResult(Vector3 position, bool grounded)
        {
            Position = position;
            Grounded = grounded;
        }
    }

    /// <summary>Ground hit: нормаль и угол к вертикали в градусах (как GroundAngle).</summary>
    public readonly struct GroundInfo
    {
        public readonly Vector3 Normal;

        /// <summary>Vector3.Angle(normal, up) — vp_FPController.cs:187-193.</summary>
        public readonly float Angle;

        public GroundInfo(Vector3 normal, float angle)
        {
            Normal = normal;
            Angle = angle;
        }
    }

    /// <summary>
    /// Мир коллизий. Реализации пишут сервер (BVH, server/Collision.cs) и клиент
    /// (CharacterController). MoveSim сам ничего не решает про стены и ступени.
    /// </summary>
    public interface ICollisionWorld
    {
        /// <summary>
        /// Сдвинуть капсулу от feet на delta с учётом геометрии.
        /// feet — низ капсулы, delta — смещение за шаг (уже умноженное на Delta).
        /// </summary>
        MoveResult Move(Vector3 feet, Vector3 delta, float radius, float height, bool grounded);

        /// <summary>
        /// Аналог SphereCast из vp_FPController.cs:454: есть ли земля под капсулой
        /// в пределах tolerance (0.081 м) от низа капсулы.
        /// </summary>
        bool CheckGround(Vector3 feet, float radius, float tolerance, out GroundInfo ground);
    }

    /// <summary>Мотор. Один вызов = один FixedUpdate клиента.</summary>
    public static class MoveSim
    {
        private const float Deg2Rad = (float)(Math.PI / 180.0);
        private const float Rad2Deg = (float)(180.0 / Math.PI);

        /// <summary>
        /// Шаг движения. weaponMass — Mass оружия из Weapons.g.cs (SetPlayerSpeed,
        /// PlayerWeapons.cs:380), у зомби 0 при PlayerSpeed 0.2.
        /// Возвращает m_Grounded после шага.
        /// </summary>
        public static bool Step(ref MoveState st, in MoveInput input, in MoveConfig cfg,
            float weaponMass, bool onLadder, ICollisionWorld world)
        {
            float dt = input.Dt;
            if (dt <= 0f) dt = MoveConfig.FixedStep;

            // vp_Component.cs:61-67: Delta = Time.deltaTime * FPS.
            float delta = dt * MoveConfig.Fps;

            // Вход на лестницу: PlayerInput.SetClimb(true) зовёт FPController.Stop()
            // (PlayerInput.cs:526-533), а тот обнуляет тягу и падение (vp_FPController.cs:623-634).
            bool ladderEntered = onLadder && !st.OnLadder;
            if (ladderEntered)
            {
                st.Throttle = Vector3.Zero;
                st.FallSpeed = 0f;
                st.LastFallSpeed = 0f;
                st.HighestFallSpeed = 0f;
                st.JumpForceAcc = 0f;
            }
            st.OnLadder = onLadder;

            // ---- вход: PlayerInput.UpdateMove -> OnValue_InputMoveVector (vp_FPController.cs:203-213)
            float wishX = input.MoveX;
            float wishZ = input.MoveZ;
            if (ladderEntered)
            {
                // Stop() очистил m_MoveVector; PlayerInput выставит его снова
                // только в следующем Update.
                wishX = 0f;
                wishZ = 0f;
            }
            float mag = (float)Math.Sqrt(wishX * wishX + wishZ * wishZ);
            if (mag > 1e-5f)          // Vector2.Normalize: kEpsilon = 1e-5
            {
                wishX /= mag;
                wishZ /= mag;
            }
            else
            {
                wishX = 0f;
                wishZ = 0f;
            }
            if (wishZ < 0f)           // vp_FPController.cs:211: value.y < 0 -> * MotorBackwardsSpeed
            {
                wishX *= cfg.MotorBackwardsSpeed;
                wishZ *= cfg.MotorBackwardsSpeed;
            }

            float yaw = input.Yaw * Deg2Rad;
            float sinYaw = (float)Math.Sin(yaw);
            float cosYaw = (float)Math.Cos(yaw);
            Vector3 forward = new Vector3(sinYaw, 0f, cosYaw);   // Transform.forward
            Vector3 right = new Vector3(cosYaw, 0f, -sinYaw);    // Transform.right

            // MotorAcceleration = PlayerSpeed - mass (PlayerInput.cs:521-523),
            // множитель 0.1 — vp_FPController.cs:287.
            float accel = (cfg.PlayerSpeed - weaponMass) * 0.1f;

            // ---- UpdateMotor (vp_FPController.cs:270-299)
            if (!onLadder)
            {
                // UpdateSlopeFactor (vp_FPController.cs:285,533-569) читает нормаль
                // прошлого ground hit и текущую тягу.
                float slopeFactor = st.Grounded ? SlopeFactor(st, cfg) : 1f;

                // vp_FPController.cs:286: air = grounded ? MotorAirSpeed : 1.
                float air = st.Grounded ? 1f : cfg.MotorAirSpeed;

                // vp_FPController.cs:287-288: (T + u * Accel*0.1 * air) * slope.
                float add = accel * air * slopeFactor;
                st.Throttle += forward * (wishZ * add);
                st.Throttle += right * (wishX * add);

                // vp_FPController.cs:289-290: только X и Z.
                float damp = 1f + cfg.MotorDamping * air;
                st.Throttle.X /= damp;
                st.Throttle.Z /= damp;
            }
            else
            {
                // UpdateThrottleFree (vp_FPController.cs:293-299): направление по камере,
                // без воздуха и без slope. Y не демпфируется здесь (его давит UpdateJump).
                float cp = (float)Math.Cos(input.Pitch * Deg2Rad);
                Vector3 camForward = new Vector3(sinYaw * cp, -(float)Math.Sin(input.Pitch * Deg2Rad), cosYaw * cp);
                st.Throttle += camForward * (wishZ * accel);
                st.Throttle += right * (wishX * accel);
                float damp = 1f + cfg.MotorDamping;
                st.Throttle.X /= damp;
                st.Throttle.Z /= damp;
            }

            // vp_FPController.cs:280: SnapToZero(m_MotorThrottle), epsilon 1e-4.
            st.Throttle = SnapToZero(st.Throttle);

            // ---- прыжок: PlayerInput.UpdateJump (PlayerInput.cs:261-288) + UpdateJump (:301-314)
            bool jumpHeld = (input.Buttons & MoveButtons.Jump) != 0;
            bool canStartJump = !onLadder
                && st.Grounded
                && st.JumpDone
                && st.GroundAngle <= cfg.SlopeLimit;   // vp_FPController.cs:683-702

            if (!onLadder && jumpHeld)
            {
                if (canStartJump)
                {
                    // OnStartJump (vp_FPController.cs:704-712).
                    st.Throttle.Y = cfg.MotorJumpForce;
                    st.JumpDone = false;
                }
            }
            else
            {
                // OnStopJump (vp_FPController.cs:714-717): в том числе на лестнице.
                st.JumpDone = true;
            }
            st.WasJumpHeld = jumpHeld;

            if (onLadder)
            {
                // UpdateJumpForceFree (vp_FPController.cs:335-341): CanStartJump() == true в free fly.
                st.JumpForceAcc += cfg.MotorJumpForceHold;
            }
            // UpdateJumpForceWalk (vp_FPController.cs:316-333) всегда выходит на первом
            // if: CanStartJump() требует землю, а при земле тоже return. Держание кнопки
            // не даёт ни баннихопа, ни второго прыжка.
            st.Throttle.Y += st.JumpForceAcc;
            st.JumpForceAcc /= 1f + cfg.MotorJumpForceHoldDamping;
            st.Throttle.Y /= 1f + cfg.MotorJumpForceDamping;

            // ---- гравитация: UpdateForces (vp_FPController.cs:343-357)
            // На лестнице PhysicsGravityModifier = 0 (PlayerInput.cs:531).
            float gravityModifier = onLadder ? 0f : cfg.PhysicsGravityModifier;
            // Приращение за шаг: -9.81 * 0.2 * 0.002 = -0.003924 при 20 мс.
            // dt пересчитан относительно фиксированного шага клиента, чтобы
            // ускорение оставалось 11.77 м/с² при любом шаге.
            float gravityStep = cfg.GravityY * gravityModifier * 0.002f * (dt / MoveConfig.FixedStep);
            if (st.Grounded && st.FallSpeed <= 0f)
            {
                st.FallSpeed = gravityStep;
            }
            else
            {
                st.FallSpeed += gravityStep;
            }
            if (st.FallSpeed < st.LastFallSpeed)
            {
                st.HighestFallSpeed = st.FallSpeed;
            }
            st.LastFallSpeed = st.FallSpeed;

            // ---- FixedMove (vp_FPController.cs:436-470)
            Vector3 moveDir = st.Throttle;
            moveDir.Y += st.FallSpeed;

            float antiBump = 0f;
            if (st.Grounded && st.Throttle.Y <= 0.001f)
            {
                // :443-447: max(stepOffset, горизонтальная длина moveDir).
                float horizontal = (float)Math.Sqrt(moveDir.X * moveDir.X + moveDir.Z * moveDir.Z);
                antiBump = Math.Max(cfg.StepOffset, horizontal);
                moveDir.Y -= antiBump;
            }

            MoveResult moved = world.Move(st.Position, moveDir * delta, cfg.Radius, cfg.Height, st.Grounded);
            Vector3 position = moved.Position;

            // :454-455: SphereCast -> m_Grounded и m_GroundHit.
            bool hadGround = st.HadGround;
            bool grounded = world.CheckGround(position, cfg.Radius, MoveConfig.GroundTolerance, out GroundInfo ground);

            // :456-469: земля пропала, а анти-бамп толкал вниз — вернуть смещение.
            if (!grounded && hadGround && antiBump != 0f)
            {
                MoveResult lifted = world.Move(position, new Vector3(0f, antiBump * delta, 0f),
                    cfg.Radius, cfg.Height, false);
                position = lifted.Position;
                // m_Grounded здесь НЕ пересчитывается — как в клиенте (:455 выше).
            }

            st.Grounded = grounded;
            if (grounded)
            {
                st.GroundNormal = ground.Normal;
                st.GroundAngle = ground.Angle;
            }

            // ---- UpdateCollisions (vp_FPController.cs:490-511): новый контакт с землёй.
            if (grounded && !hadGround)
            {
                st.FallImpact = -st.HighestFallSpeed;
                st.Throttle.Y = 0f;
                st.JumpForceAcc = 0f;
                st.HighestFallSpeed = 0f;
            }
            st.HadGround = grounded;
            st.Position = position;

            return grounded;
        }

        /// <summary>vp_FPController.cs:533-569 без изменений.</summary>
        private static float SlopeFactor(in MoveState st, in MoveConfig cfg)
        {
            float angle = Angle(st.GroundNormal, st.Throttle);   // Vector3.Angle(normal, throttle)
            float factor = 1f + (1f - angle / 90f);
            if ((float)Math.Abs(1f - factor) < 0.01f)
            {
                return 1f;
            }
            if (factor > 1f)
            {
                if (cfg.MotorSlopeSpeedDown == 1f)
                {
                    return (1f / factor) * 1.2f;
                }
                return factor * cfg.MotorSlopeSpeedDown;
            }
            factor = cfg.MotorSlopeSpeedUp == 1f ? factor * 1.2f : factor * cfg.MotorSlopeSpeedUp;
            return st.GroundAngle > cfg.SlopeLimit ? 0f : factor;
        }

        /// <summary>Unity Vector3.Angle: acos(dot/(|a||b|)), нулевой вектор даёт 0.</summary>
        private static float Angle(Vector3 from, Vector3 to)
        {
            float denom = (float)Math.Sqrt(from.LengthSquared() * to.LengthSquared());
            if (denom < 1e-15f)
            {
                return 0f;
            }
            float dot = Vector3.Dot(from, to) / denom;
            if (dot < -1f) dot = -1f;
            if (dot > 1f) dot = 1f;
            return (float)Math.Acos(dot) * Rad2Deg;
        }

        /// <summary>vp_MathUtility.cs:36-42, epsilon 1e-4.</summary>
        private static Vector3 SnapToZero(Vector3 v)
        {
            const float epsilon = 0.0001f;
            if (Math.Abs(v.X) < epsilon) v.X = 0f;
            if (Math.Abs(v.Y) < epsilon) v.Y = 0f;
            if (Math.Abs(v.Z) < epsilon) v.Z = 0f;
            return v;
        }
    }
}
