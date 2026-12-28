using FireAlt.Core.Rendering;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FireAlt.Core.Tests
{
    public class CameraSpaceUIDocumentScalerTests
    {
        [Test]
        public void EnableDisableAndPanelReloadUseCurrentCameraAndPlane()
        {
            var cameraObject = new GameObject("Camera");
            var panelObject = new GameObject("Panel");
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                cameraObject.transform.position = new Vector3(2f, 3f, 4f);
                panelObject.SetActive(false);
                var renderer = panelObject.AddComponent<PanelRenderer>();
                renderer.panelSettings = settings;
                var scaler = panelObject.AddComponent<CameraSpaceUIDocumentScaler>();
                scaler.referenceCamera = camera;
                scaler.planeDistance = 0.5f;

                panelObject.SetActive(true);
                scaler.ForceUpdate();
                Assert.That(panelObject.transform.position, Is.EqualTo(new Vector3(2f, 3f, 4.5f)));

                ((IPanelComponent)renderer).PerformValidation(true);
                cameraObject.transform.position = new Vector3(6f, 7f, 8f);
                scaler.ForceUpdate();
                Assert.That(panelObject.transform.position, Is.EqualTo(new Vector3(6f, 7f, 8.5f)));

                panelObject.SetActive(false);
                panelObject.SetActive(true);
                scaler.ForceUpdate();
                Assert.That(panelObject.transform.position, Is.EqualTo(new Vector3(6f, 7f, 8.5f)));
            }
            finally
            {
                Object.DestroyImmediate(panelObject);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(settings);
            }
        }
    }
}
