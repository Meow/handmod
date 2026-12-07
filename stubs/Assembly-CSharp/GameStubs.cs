// Signatures only. See Assembly-CSharp.csproj for why this exists.
using UnityEngine;

public class Body : MonoBehaviour
{
    public bool isRight;
    public int handSlot;
    public Limb[] limbs;
    public InventorySlot[] slots;

    public void SwitchDir() { }
}

public class Limb : MonoBehaviour
{
    public Body body;
    public bool dismembered;
}

public class InventorySlot : MonoBehaviour
{
    public Body body;
    public Limb limb;
    public int slot;
    public int spriteSortOrder;
    public bool isHand;
}

public class Minigame
{
}

public class MinigameBase : MonoBehaviour
{
    public static MinigameBase main;
    public RectTransform handTransform;
    public Minigame currentMinigame;

    public Body body => null;

    public void UpdateHandSprite(bool force) { }
}

public class PlayerCamera : MonoBehaviour
{
    public static PlayerCamera main;
    public Body body;
}
