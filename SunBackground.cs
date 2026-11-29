using System;
using Assets.Scripts;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class SunBackground : IDisposable
{
    private const float ReferenceDistance = 190f;
    private readonly WorldSettingData _world;
    private readonly Light _sun;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly int _pass;
    private readonly Vector3 _diameter;
    private readonly CommandBuffer _commands;
    private Camera? _camera;

    internal SunBackground(WorldSettingData world, Light sun, Material material, float diameter)
    {
        _world = world;
        _sun = sun;
        _material = material;
        _diameter = Vector3.one * diameter;
        _pass = material.FindPass("FORWARD");
        if (_pass < 0) throw new InvalidOperationException("The star material has no forward render pass.");
        var primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        primitive.SetActive(false);
        _mesh = primitive.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(primitive);
        _commands = new CommandBuffer { name = "World Creator sun background" };
        Camera.onPreCull += BeforeCameraCull;
    }

    private void BeforeCameraCull(Camera camera)
    {
        if (camera != CameraController.CurrentCamera || !ReferenceEquals(WorldSetting.Current?.Data, _world) || _sun == null)
        {
            if (camera == _camera) DetachCamera();
            return;
        }

        if (_camera != camera)
        {
            DetachCamera();
            _camera = camera;
            camera.AddCommandBuffer(CameraEvent.AfterSkybox, _commands);
        }

        _commands.Clear();
        var direction = OrbitalSimulation.WorldSunVector.normalized;
        if (!(direction.sqrMagnitude > 0)) return;

        var center = camera.transform.position + direction * ReferenceDistance;
        var model = Matrix4x4.TRS(center, _sun.transform.rotation, _diameter);
        var projection = camera.projectionMatrix;
        _commands.SetProjectionMatrix(AtFarDepth(projection));
        _commands.DrawMesh(_mesh, model, _material, 0, _pass);
        _commands.SetProjectionMatrix(projection);
    }

    internal static Matrix4x4 AtFarDepth(Matrix4x4 projection)
    {
        // In Unity's camera projection convention z = w is the far plane, leaving x, y and w unchanged.
        projection.SetRow(2, projection.GetRow(3));
        return projection;
    }

    private void DetachCamera()
    {
        if (_camera != null) _camera.RemoveCommandBuffer(CameraEvent.AfterSkybox, _commands);
        _camera = null;
    }

    public void Dispose()
    {
        Camera.onPreCull -= BeforeCameraCull;
        DetachCamera();
        _commands.Release();
    }
}
