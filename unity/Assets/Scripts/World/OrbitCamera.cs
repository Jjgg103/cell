// Cámara orbital: botón derecho (o izquierdo + Alt) gira, rueda acerca hacia el punto bajo el
// cursor (el orgánulo que se señala queda fijo en pantalla), botón central desplaza.
// FocusOn() vuela suavemente hacia un orgánulo. Ignora la entrada cuando el puntero está sobre la UI.
using UnityEngine;

namespace Cell.World
{
    public sealed class OrbitCamera : MonoBehaviour
    {
        public Vector3 target = Vector3.zero;
        public float distance = 48f, minDistance = 3f, maxDistance = 120f;
        public float yaw = -35f, pitch = 22f;
        public float rotateSpeed = 4f, zoomSpeed = 0.12f, panSpeed = 0.004f;
        public bool autoRotate = true;

        /// <summary>La UI indica si el puntero está sobre un panel (no mover la cámara).</summary>
        public System.Func<bool> pointerOverUi;

        Vector3 goalTarget;
        float goalDistance;
        float shift, goalShift;   // desplazamiento lateral (fracción de la distancia): deja el objetivo a la izquierda
        float idle;

        void Start()
        {
            goalTarget = target;
            goalDistance = distance;
        }

        /// <param name="sideShift">Fracción de la distancia que se desplaza la cámara a la derecha, para
        /// que el objetivo quede a la izquierda de la pantalla (deja sitio a la vista de enfoque).</param>
        public void FocusOn(Vector3 point, float dist, float sideShift = 0)
        {
            goalTarget = point;
            goalDistance = Mathf.Clamp(dist, minDistance, maxDistance);
            goalShift = sideShift;
            autoRotate = false;
        }

        /// <summary>
        /// Acerca (k &lt; 1) o aleja (k &gt; 1) la cámara dejando fijo en pantalla el punto bajo el cursor:
        /// el objetivo y la cámara se escalan respecto a ese punto. Se prefieren los orgánulos internos a
        /// la membrana y al citosol, que lo envuelven todo.
        /// </summary>
        void ZoomTowardCursor(float k)
        {
            float nd = Mathf.Clamp(goalDistance * k, minDistance, maxDistance);
            k = nd / Mathf.Max(goalDistance, 1e-3f);
            var cam = GetComponent<Camera>();
            if (cam != null && Mathf.Abs(k - 1f) > 1e-4f && CursorPoint(cam, out var p))
            {
                goalTarget = p + (goalTarget - p) * k;
                // si se aleja mucho, vuelve poco a poco al centro de la célula
                if (k > 1f) goalTarget = Vector3.Lerp(goalTarget, Vector3.zero, Mathf.Clamp01((nd - 40f) / 80f) * 0.3f);
            }
            goalDistance = nd;
        }

        static bool CursorPoint(Camera cam, out Vector3 point)
        {
            point = default;
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            var hits = Physics.RaycastAll(ray, 500f);
            float best = float.MaxValue, fallback = float.MaxValue;
            foreach (var h in hits)
            {
                var tag = h.collider.GetComponentInParent<OrganelleTag>();
                bool outer = tag == null || tag.organelleId == "membrana" || tag.organelleId == "citosol";
                if (outer) fallback = Mathf.Min(fallback, h.distance);
                else best = Mathf.Min(best, h.distance);
            }
            float d = best < float.MaxValue ? best : fallback;
            if (d == float.MaxValue) return false;
            point = ray.GetPoint(d);
            return true;
        }

        public void ResetView()
        {
            goalTarget = Vector3.zero;
            goalDistance = 48f;
            goalShift = 0;
        }

        void LateUpdate()
        {
            bool overUi = pointerOverUi != null && pointerOverUi();
            bool rotating = Input.GetMouseButton(1) || (Input.GetMouseButton(0) && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)));
            if (!overUi)
            {
                if (rotating)
                {
                    yaw += Input.GetAxis("Mouse X") * rotateSpeed;
                    pitch -= Input.GetAxis("Mouse Y") * rotateSpeed;
                    autoRotate = false;
                    idle = 0;
                }
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f) ZoomTowardCursor(Mathf.Clamp(1f - wheel * zoomSpeed, 0.5f, 1.5f));
                if (Input.GetMouseButton(2))
                {
                    var right = transform.right;
                    var up = transform.up;
                    goalTarget -= (right * Input.GetAxis("Mouse X") + up * Input.GetAxis("Mouse Y")) * goalDistance * panSpeed * 25f;
                }
            }
            if (Input.GetKeyDown(KeyCode.Home)) ResetView();

            idle += Time.unscaledDeltaTime;
            if (autoRotate || idle > 60f) yaw += Time.unscaledDeltaTime * 4f;

            pitch = Mathf.Clamp(pitch, -85f, 85f);
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f);
            target = Vector3.Lerp(target, goalTarget, k);
            distance = Mathf.Lerp(distance, goalDistance, k);
            shift = Mathf.Lerp(shift, goalShift, k);
            var rot = Quaternion.Euler(pitch, yaw, 0);
            transform.SetPositionAndRotation(target - rot * Vector3.forward * distance + rot * Vector3.right * (shift * distance), rot);
        }
    }
}
