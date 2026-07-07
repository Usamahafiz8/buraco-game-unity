using UnityEngine;

namespace Buraco
{
    public class MeldTargetTag : MonoBehaviour
    {
        public int PlayerIndex = -1;
        public int MeldIndex = -1;

        // 2v2 shared meld ownership
        public bool IsTeamMeld;
        public bool IsLocalTeamMeld;
        public string TeamId;
    }
}