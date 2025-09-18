using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using SimpleFileBrowser;

public class ImageTexturePicker : MonoBehaviour
{
    [Header("Renderer del objeto")]
    public Renderer targetRenderer;
    [Tooltip("URP: _BaseMap | Built-in: _MainTex | HDRP: _BaseColorMap")]
    public string texturePropertyName = "_BaseMap";

    [Header("Ajustes UI en VR")]
    public float uiDistance = 1.5f;               // distancia frente a la cámara
    public Vector2 uiSize = new Vector2(1000, 700);// tamaño lógico del canvas
    public float uiScale = 0.002f;                // escala para VR
    public string uiLayerName = "UI";             // capa opcional para la UI

    bool isOpen = false;
    FileBrowser currentFB = null;
    [SerializeField] Behaviour teleportInteractorToDisable;

    Material runtimeMat;

    void Awake()
    {
        if (!targetRenderer) targetRenderer = GetComponent<Renderer>();
        if (targetRenderer)
        {
            // Instancia de material para no tocar sharedMaterial
            runtimeMat = new Material(targetRenderer.sharedMaterial);
            targetRenderer.material = runtimeMat;
        }

        var si = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();
        if (si) si.selectEntered.AddListener(OnSelectEntered);
    }

    void OnDestroy()
    {
        var si = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable>();
        if (si) si.selectEntered.RemoveListener(OnSelectEntered);
    }

    void OnSelectEntered(SelectEnterEventArgs args)
    {
        if (isOpen) return;
        OpenFilePicker();
    }

    public void OpenFilePicker()
    {
        CleanupAllPickers();
        
        isOpen = true;

        FileBrowser.SetFilters(true, new FileBrowser.Filter("Images", ".png", ".jpg", ".jpeg", ".bmp", ".tga"));
        FileBrowser.SetDefaultFilter(".png");
        FileBrowser.SingleClickMode = true;

        FileBrowser.ShowLoadDialog(
            onSuccess: paths =>
            {
                if (paths != null && paths.Length > 0) ApplyTexture(paths[0]);
                ClosePicker();
            },
            onCancel: () => { ClosePicker(); },
            FileBrowser.PickMode.Files,
            allowMultiSelection: false,
            initialPath: null, initialFilename: null,
            title: "Selecciona una imagen", loadButtonText: "Usar esta"
        );

        StartCoroutine(SetupSfbCanvasForVR());
    }

    IEnumerator SetupSfbCanvasForVR()
    {
        // espera a que el plugin instancie su UI
        yield return null; yield return null;

        currentFB = FindObjectOfType<SimpleFileBrowser.FileBrowser>();
        if (!currentFB) yield break;

        var canvas = currentFB.GetComponentInParent<Canvas>();
        var rect = canvas ? canvas.GetComponent<RectTransform>() : null;
        if (!canvas || !rect) yield break;

        // --- Configuración básica segura ---
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvas.sortingOrder = 2000;

        // Evitar size 0 o NaN
        var safeSize = new Vector2(
            Mathf.Max(100f, uiSize.x),
            Mathf.Max(100f, uiSize.y)
        );
        rect.sizeDelta = safeSize;

        // Evitar escala 0 o NaN
        float s = Mathf.Clamp(uiScale, 0.0005f, 0.01f); // 0.002 es cómodo en VR
        rect.localScale = Vector3.one * s;

        // Posicionar frente a la cámara con dirección segura
        var cam = Camera.main ? Camera.main.transform : null;
        if (cam)
        {
            float d = Mathf.Max(0.5f, uiDistance);             // distancia mínima
            Vector3 targetPos = cam.position + cam.forward * d;
            Vector3 dir = targetPos - cam.position;
            if (dir.sqrMagnitude < 1e-6f) dir = cam.forward;    // evita vector cero

            canvas.transform.position = targetPos;
            canvas.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }

        // Raycaster XR para poder hacer click con el pointer
        if (!canvas.GetComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>())
            canvas.gameObject.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>();

        // Asegura anchors/pivot centrados (evita AABB extraños)
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
    }

    void HideSfbCanvas()
    {
        var fb = FindObjectOfType<FileBrowser>();
        if (fb)
        {
            var canvas = fb.GetComponentInParent<Canvas>();
            if (canvas) canvas.gameObject.SetActive(false);
        }
    }

    static void SetLayerRecursively(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform t in go.transform) SetLayerRecursively(t.gameObject, layer);
    }

    void ApplyTexture(string path)
    {
        if (string.IsNullOrEmpty(path) || targetRenderer == null) return;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);

            if (!tex.LoadImage(bytes))
            {
                Debug.LogError("No se pudo cargar la imagen (¿formato no soportado?).");
                return;
            }

            // Configura wrap y filtro para que se vea bien
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply();

            // Si el MeshRenderer tiene varios materiales, aplica a todos
            var mats = targetRenderer.materials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;

                // Para URP Lit, usa _BaseMap
                if (mats[i].HasProperty("_BaseMap"))
                {
                    mats[i].SetTexture("_BaseMap", tex);
                    mats[i].SetTextureScale("_BaseMap", Vector2.one);
                    mats[i].SetTextureOffset("_BaseMap", Vector2.zero);
                    Debug.Log($"[ApplyTexture] Textura aplicada a material {i} usando _BaseMap");
                }
                else
                {
                    // Si no tiene _BaseMap, intenta mainTexture
                    mats[i].mainTexture = tex;
                    Debug.LogWarning($"[ApplyTexture] Shader no tiene _BaseMap, usando mainTexture en material {i}");
                }
            }

            targetRenderer.materials = mats; // reasigna para que Unity lo refresque
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"Error leyendo la imagen: {ex.Message}");
        }
    }

    void ClosePicker()
    {
        // Rehabilita Teleport si lo desactivaste
        if (teleportInteractorToDisable) teleportInteractorToDisable.enabled = true;

        // Destruye el canvas del picker para que no queden overlays/pantallas azules
        if (currentFB != null)
        {
            var canvas = currentFB.GetComponentInParent<Canvas>();
            if (canvas) Destroy(canvas.gameObject);
            currentFB = null;
        }

        isOpen = false;
    }
    
    void CleanupAllPickers()
    {
        var all = FindObjectsOfType<SimpleFileBrowser.FileBrowser>();
        foreach (var fb in all)
        {
            var c = fb.GetComponentInParent<Canvas>();
            if (c) Destroy(c.gameObject);
        }
    }
}