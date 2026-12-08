using UnityEngine;

namespace Cell.World
{
    /// <summary>
    /// Punto de anclaje de los canales de partículas ("sinusoide", "citosol", "mitocondria"…, los
    /// valores from/to de "channels" del modelo). El radio dispersa las partículas a su alrededor.
    /// </summary>
    public sealed class AnchorPoint : MonoBehaviour
    {
        public string anchorId;
        public float radius = 0.5f;
    }
}
