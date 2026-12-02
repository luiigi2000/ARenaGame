using UnityEngine;

/// <summary>
/// Base class for everything the staff can cast. To add a new spell:
///   1. Make a script that inherits from Spell (see FireballSpell for a click-to-cast one,
///      ForceFieldSpell for a hold-to-cast one).
///   2. Add it to the same object as the StaffController. It shows up in the E-key cycle automatically.
/// </summary>
[RequireComponent(typeof(StaffController))]
public abstract class Spell : MonoBehaviour
{
    [Header("Spell")]
    public string spellName = "Spell";

    [Tooltip("Colour of the staff's orb while this spell is selected.")]
    public Color color = Color.white;

    /// <summary>The staff this spell belongs to (set automatically).</summary>
    protected StaffController staff;

    /// <summary>Short text shown under the spell list on screen, e.g. "Shield 80%".</summary>
    public virtual string Status
    {
        get { return ""; }
    }

    public void Bind(StaffController owner)
    {
        staff = owner;
    }

    /// <summary>The spell was just selected with E.</summary>
    public virtual void OnEquipped() { }

    /// <summary>The spell was just deselected with E. Stop anything that needs holding.</summary>
    public virtual void OnUnequipped() { }

    /// <summary>The cast button went down.</summary>
    public virtual void OnCastPressed() { }

    /// <summary>Called every frame while the cast button is held (including the frame it went down).</summary>
    public virtual void OnCastHeld(float deltaTime) { }

    /// <summary>The cast button was let go.</summary>
    public virtual void OnCastReleased() { }
}
