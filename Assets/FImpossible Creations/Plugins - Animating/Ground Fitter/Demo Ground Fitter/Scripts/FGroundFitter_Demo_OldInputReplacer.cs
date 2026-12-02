using UnityEngine;
#if ENABLE_INPUT_SYSTEM
#if UNITY_6000_0_OR_NEWER
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
#endif
#endif

namespace FIMSpace.GroundFitter
{
    public class FGroundFitter_Demo_OldInputReplacer : MonoBehaviour
    {
        void Start()
        {
#if ENABLE_INPUT_SYSTEM
#if UNITY_6000_0_OR_NEWER
            StandaloneInputModule oldInput = gameObject.GetComponent<StandaloneInputModule>();
            if ( oldInput)
            {
                Destroy( oldInput );
                gameObject.AddComponent<InputSystemUIInputModule>();
            }
#endif
#endif
        }
    }
}