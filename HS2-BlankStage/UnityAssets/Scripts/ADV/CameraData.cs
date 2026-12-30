using System;
using UnityEngine;

namespace ADV.EventCG
{
    /// <summary>HS2 の ADV.EventCG.CameraData のスタブ。camPos に付ける</summary>
    public class CameraData : MonoBehaviour
    {
        [SerializeField] private float _fieldOfView = 45f;
        [SerializeField] private Vector3 _minPos;
        [SerializeField] private Vector3 _maxPos;
        [SerializeField] private Vector3 _minAng;
        [SerializeField] private Vector3 _maxAng;
    }
}
