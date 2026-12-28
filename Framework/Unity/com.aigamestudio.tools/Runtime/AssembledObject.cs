using UnityEngine;

namespace AIGameStudio.Tools
{
    /// <summary>Marks an object that came from a scene specification, so that assembling again updates it instead of adding a copy.</summary>
    [DisallowMultipleComponent]
    public sealed class AssembledObject : MonoBehaviour
    {
        [SerializeField] private string id;
        public string Id { get => id; set => id = value; }
    }
}
