// Cámara orbital: botón derecho (o izquierdo + Alt) gira, rueda acerca, botón central desplaza.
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
                if (Mathf.Abs(wheel) > 0.01f) goalDistance = Mathf.Clamp(goalDistance * (1f - wheel * zoomSpeed), minDistance, maxDistance);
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
