using UnityEngine;
using UnityEngine.AI;

namespace FIMSpace.GroundFitter
{
    public class FGroundFitter_Demo_NavMeshInput : MonoBehaviour
    {
        public NavMeshAgent TargetAgent;

        void Update()
        {
            if (FUVH.IsLeftMouseButtonJustPressedDown())
            {
                if (TargetAgent)
                {
                    Ray ray = Camera.main.ScreenPointToRay(FUVH.GetMousePosition());

                    RaycastHit hit;
                    if (Physics.Raycast(ray.origin, ray.direction, out hit))
                    {
                        NavMeshHit navMeshHit;
                        if (NavMesh.SamplePosition(hit.point, out navMeshHit, 1, 1))
                        {
                            TargetAgent.SetDestination(navMeshHit.position);
                        }
                    }
                }
            }
        }
    }
}