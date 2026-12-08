using UnityEngine;

namespace Cell.World
{
    /// <summary>Raíz de la célula construida (procedural o cargada del prefab).</summary>
    public sealed class CellRoot : MonoBehaviour
    {
        public Vector3 cellSize = new Vector3(26, 20, 22);
    }
}
