using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>A named position from a level (player start, enemy, boss, checkpoint ...).</summary>
    public sealed class LevelMarker : MonoBehaviour
    {
        public string Kind, Type, Room, Reference;
        private void OnDrawGizmos()
        {
            Gizmos.color = Kind == "player_spawn" ? Color.green : Kind == "boss" ? Color.magenta : Kind == "enemy" ? Color.red : Color.yellow;
            Gizmos.DrawWireSphere(transform.position, 0.4f);
        }
    }
}
