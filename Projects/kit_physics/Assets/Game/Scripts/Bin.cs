using UnityEngine;

namespace Game
{
    /// <summary>A slot at the bottom. Its multiplier applies to the value of one peg hit.</summary>
    public sealed class Bin : MonoBehaviour
    {
        [SerializeField, Min(1)] private int multiplier = 2;
        public int Multiplier => multiplier;
    }
}
