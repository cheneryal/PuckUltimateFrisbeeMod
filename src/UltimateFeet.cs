using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // FEET ON THE GROUND
    // =========================================================================
    // The animations have a flat floor of their own, at the height of the body they belong to. The body is not
    // always there: it hovers up to 0.4 m lower while crouching and for a few seconds after a dive, until it has
    // its balance back, and it lies 0.2 m above the ground after a layout. So the athlete is first moved up or
    // down until that floor is the ground. After that each foot goes as high above the ground below it as the
    // animation has it above its floor, and the knee bends for it. Nothing changes for somebody standing on the
    // flat field or in the air, and nothing here touches the physics.
    // =========================================================================
    public sealed class UltimateFeet
    {
        private const float MostUp = 0.6f;
        private const float MostDown = 0.3f;
        private const float LiftSpeed = 3.5f;   // m/s
        private const float KneesTake = 0.12f;  // so much is left to the knees: landing after a jump, getting up
        private const float LiesUpTo = 0.24f;   // a body lying on the ground has its origin up to so high above it
        private const float FliesFrom = 0.6f;   // and from here on it is in the air

        private sealed class Leg
        {
            public Transform Thigh, Shin, Foot;
            public float Lift;
        }

        private readonly Transform _rig;
        private readonly Leg _left, _right;
        private float _offset;      // how much higher than the body the athlete is
        private float _lying;       // 0 standing .. 1 lying

        /// <summary>How much higher each foot is than the animation has it above the body.</summary>
        public float LeftLift => _left.Lift + _offset;
        public float RightLift => _right.Lift + _offset;

        public UltimateFeet(Transform rig)
        {
            _rig = rig;
            _left = Find(rig, "mixamorig:Left");
            _right = Find(rig, "mixamorig:Right");
        }

        private static Leg Find(Transform rig, string side)
        {
            var leg = new Leg();
            foreach (Transform bone in rig.GetComponentsInChildren<Transform>(true))
            {
                if (bone.name == side + "UpLeg") leg.Thigh = bone;
                else if (bone.name == side + "Leg") leg.Shin = bone;
                else if (bone.name == side + "Foot") leg.Foot = bone;
            }
            if (leg.Thigh == null || leg.Shin == null) leg.Foot = null;
            return leg;
        }

        public void Relax()
        {
            _left.Lift = 0f;
            _right.Lift = 0f;
            if (_offset == 0f) return;
            _offset = 0f;
            _rig.localPosition = Vector3.zero;
        }

        /// <summary>After the animation, every frame: the whole athlete, before anything reaches for something.</summary>
        public void Settle(PlayerBody body, bool lying)
        {
            Vector3 at = body.transform.position;
            float height = at.y - UltimatePark.FloorUnder(at + Vector3.up * 0.6f);
            _lying = Mathf.MoveTowards(_lying, lying ? 1f : 0f, Time.deltaTime * 6f);
            _offset = Mathf.MoveTowards(_offset, Offset(height, _lying, body.IsSliding ? 0f : KneesTake), Time.deltaTime * LiftSpeed);
            _rig.localPosition = _rig.parent != null ? _rig.parent.InverseTransformVector(new Vector3(0f, _offset, 0f)) : Vector3.zero;
        }

        /// <summary>height: of the body above the ground, below zero when it is in it.</summary>
        private static float Offset(float height, float lying, float knees)
        {
            float standing = Mathf.Max(height, -knees);
            float flat = height >= FliesFrom ? height : Mathf.Max(0f, height - LiesUpTo) * (FliesFrom / (FliesFrom - LiesUpTo));
            return Mathf.Clamp(Mathf.Lerp(standing, flat, lying) - height, -LiesUpTo, MostUp);
        }

        /// <summary>After the animation, every frame: each foot.</summary>
        public void Plant(PlayerBody body, Vector3 forward, bool standing)
        {
            float upright = standing ? Mathf.Clamp01((body.transform.up.y - 0.7f) * 4f) : 0f;
            bool onGround = body.IsGrounded && !body.IsJumping;
            float floorY = body.transform.position.y + _offset;
            Plant(_left, floorY, upright, onGround, forward);
            Plant(_right, floorY, upright, onGround, forward);
        }

        private static void Plant(Leg leg, float floorY, float upright, bool onGround, Vector3 forward)
        {
            if (leg.Foot == null) return;
            Vector3 ankle = leg.Foot.position;
            float lift = UltimatePark.FloorUnder(new Vector3(ankle.x, floorY + 0.6f, ankle.z), out Vector3 slope) - floorY;
            lift = lift > 0f ? Mathf.Min(lift, MostUp) : onGround ? Mathf.Max(lift, -MostDown) : 0f;
            leg.Lift = Mathf.MoveTowards(leg.Lift, lift * upright, Time.deltaTime * LiftSpeed);

            // A foot in the air doesn't follow the slope
            float tilt = upright * (1f - Mathf.Clamp01((ankle.y - floorY - 0.17f) / 0.2f));
            bool sloped = slope.y < 0.9995f && tilt > 0.01f && onGround;
            if (Mathf.Abs(leg.Lift) < 0.004f && !sloped) return;

            Quaternion sole = leg.Foot.rotation;
            Bend(leg.Thigh, leg.Shin, leg.Foot, ankle + Vector3.up * leg.Lift, forward);
            leg.Foot.rotation = sloped
                ? Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, slope), tilt) * sole
                : sole;
        }

        /// <summary>Two bones to a target. The knee goes on pointing where it did; a straight leg bends forwards.</summary>
        public static void Bend(Transform thigh, Transform shin, Transform foot, Vector3 target, Vector3 forward)
        {
            Vector3 hip = thigh.position;
            Vector3 knee = shin.position;
            float upper = Vector3.Distance(hip, knee);
            float lower = Vector3.Distance(knee, foot.position);
            Vector3 way = target - hip;
            float far = Mathf.Clamp(way.magnitude, Mathf.Abs(upper - lower) + 0.02f, (upper + lower) * 0.995f);
            if (upper < 0.01f || lower < 0.01f || way.sqrMagnitude < 1e-6f) return;
            way.Normalize();

            Vector3 pole = knee - hip + forward * (upper * 0.12f);
            pole -= way * Vector3.Dot(pole, way);
            if (pole.sqrMagnitude < 1e-7f) return;
            pole.Normalize();

            float along = (upper * upper - lower * lower + far * far) / (2f * far);
            float aside = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            thigh.rotation = Quaternion.FromToRotation(knee - hip, way * along + pole * aside) * thigh.rotation;
            knee = shin.position;
            shin.rotation = Quaternion.FromToRotation(foot.position - knee, hip + way * far - knee) * shin.rotation;
        }

        /// <summary>Turns something that lies level so that it lies along the ground below; level again higher up.</summary>
        public static Quaternion AlongGround(Vector3 position)
        {
            float height = position.y - UltimatePark.FloorUnder(position + Vector3.up * 0.4f, out Vector3 slope);
            if (slope.y > 0.9995f) return Quaternion.identity;
            return Quaternion.Slerp(Quaternion.FromToRotation(Vector3.up, slope), Quaternion.identity, (height - 0.35f) / 0.6f);
        }
    }
}
