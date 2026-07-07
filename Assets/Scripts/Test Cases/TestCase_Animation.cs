using UnityEngine;
using System;
using NUnit.Framework;
using System.Security;
using System.Drawing;
using UnityEngine.AdaptivePerformance;
using Unity.VisualScripting;

namespace CardGame.TestCase
{
    public class TestCase_Animation : MonoBehaviour
    {
        public Transform[] PointAs;
        public Transform[] PointBs;
        public CustomAnimationData data;

        public Transform[] Targets;

        public bool IsAwaitable = false;

        public bool IsRunning = false;



        void Update()
        {
            if (Input.GetKeyDown(KeyCode.S)) Test();
        }

        [ContextMenu("Animate Test Case")]
        async void Test()
        {
            if (IsRunning) return;
            IsRunning = true;
            for (int i = 0; i < Targets.Length; i++)
            {
                var positionStart = PointAs[i].position;
                var positionEnd = PointBs[i].position;

                var mainTarget = Targets[i];

                CustomAnimationData newData = new CustomAnimationData()
                {
                    Curve = data.Curve,
                    DesiredDuration = data.DesiredDuration,
                    EndingPoint = positionEnd,
                    StartingPoint = positionStart,
                    SlowDownStrength = data.SlowDownStrength,
                    DataForRotation = data.DataForRotation,
                    DataForScaling = data.DataForScaling
                };

                if (IsAwaitable) await GameplayAnimation.Animate(newData, mainTarget, per => { });
                else GameplayAnimation.Animate(newData, mainTarget, per => { });


            }

            IsRunning = false;
        }

        // [ContextMenu("Animate Test Case 2")]
        // async void Test2()
        // {
        //     data.StartingPoint = PointA.position;
        //     data.EndingPoint = PointB.position;
        //     await GameplayAnimation.AnimateWithSlowdown(data,Target,per=>{});
        // }
    }

}