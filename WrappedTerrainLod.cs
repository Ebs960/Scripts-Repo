using UnityEngine;

public sealed class WrappedTerrainLod : MonoBehaviour
{
    HexMapChunk chunk;
    MeshFilter filter;
    MeshRenderer rendererCopy;
    int lastLod;
    public void Bind(HexMapChunk source, MeshFilter target, MeshRenderer renderer)
    {
        chunk = source;
        filter = target;
        rendererCopy = renderer;
    }

    public void Refresh(Camera camera, Plane[] planes, CampaignTerrainStyleProfile profile,float scale)
    {
        if (!chunk || !filter || !rendererCopy) return;
        bool visible = GeometryUtility.TestPlanesAABB(planes,rendererCopy.bounds);
        rendererCopy.forceRenderingOff = !visible;
        if (!visible || !profile || !camera) return;
        int quality = (int)profile.ActiveTerrainQuality;
        float multiplier = scale * profile.qualityLodDistances[quality];
        float distance = Mathf.Sqrt(rendererCopy.bounds.SqrDistance(camera.transform.position));
        if (camera.orthographic) distance = Mathf.Max(distance,camera.orthographicSize*0.5f);
        var mesh = chunk.MeshAtDistance(distance,profile.mediumReliefDistance*multiplier,
            profile.distantReliefDistance*multiplier,Mathf.Max(0,2-quality),ref lastLod);
        if (filter.sharedMesh != mesh) filter.sharedMesh = mesh;
    }
}
