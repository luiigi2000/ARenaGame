using UnityEngine;

/// <summary>Small helpers for the placeholder visuals (spheres, staff) the spells build in code.</summary>
public static class SpellFx
{
    /// <summary>A flat, see-through-capable material that works in the built-in and URP pipelines.</summary>
    public static Material MakeUnlit(Color color)
    {
        Shader shader = Shader.Find("Sprites/Default");

        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
            return null;

        Material material = new Material(shader);
        material.color = color;
        return material;
    }

    /// <summary>Primitives come with a collider. Placeholder visuals must not have one, or they push the player around.</summary>
    public static void RemoveCollider(GameObject go)
    {
        Collider collider = go.GetComponent<Collider>();

        if (collider != null)
            UnityEngine.Object.Destroy(collider);
    }
}
