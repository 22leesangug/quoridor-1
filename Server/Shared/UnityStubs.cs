// The game's rule and log code is shared with Unity. Outside Unity these few names are all it needs.
namespace UnityEngine
{
    public class Transform { }

    public static class Mathf
    {
        public static float Abs(float v) { return v < 0f ? -v : v; }
    }
}
