using UnityEngine;
using FrankaVR.Welding;

namespace FrankaVR.V5
{
    /// <summary>
    /// Genera las piezas de practica con geometria simple para mobile.
    /// Mantiene la superficie de trabajo cerca de la altura de la Chapa original para no
    /// cambiar el alcance del Panda que ya fue calibrado.
    /// </summary>
    public class TrainingWorkpieceFactoryV5 : MonoBehaviour
    {
        [Header("Referencias")]
        public WeldSeam Seam;
        public Transform LegacyChapa;
        public Transform CustomOrigin;

        [Header("Comportamiento")]
        public bool HideLegacyChapa = true;
        public bool BuildOnStart = false;
        public string InitialOrderId = "N1";

        [Header("Dimensiones visuales")]
        public float PlateLength = 0.32f;
        [Tooltip("Costuras rectas de afuera hacia la base del robot. Con arrastre el mango se inclina " +
                 "hacia el avance: asi el flange queda cerca y el codo flexionado con el electrodo de 350 mm.")]
        public bool WeldTowardRobot = true;
        public float PlateWidth = 0.18f;
        public float ButtGap = 0.004f;
        public float PipeSectionLength = 0.18f;
        public float PipeGap = 0.005f;
        public float PipeInnerRatio = 0.82f;
        public int LineSamples = 60;
        public int PathSamples = 96;
        [Header("Mensula con cartelas")]
        [Tooltip("Distancia del centro de trabajo a la cara de la placa vertical, hacia el robot.")]
        // La torcha apunta hacia el robot en M1: acercar la pieza para que la muneca no quede al limite.
        public Vector3 BracketShift = new Vector3(-0.10f, 0f, 0f);
        public float BracketPlateOffset = 0.06f;
        public float BracketBaseLength = 0.20f;
        public float BracketWidth = 0.22f;
        public float BracketPlateHeight = 0.10f;
        public float BracketThickness = 0.010f;
        public float GussetLeg = 0.07f;
        public float GussetThickness = 0.008f;
        public float GussetSpacing = 0.14f;
        public int CircleSamples = 84;

        [Header("Materiales")]
        public Color SteelColor = new Color(0.30f, 0.32f, 0.35f, 1f);
        public Color EdgeColor = new Color(0.10f, 0.11f, 0.12f, 1f);
        public Color SupportColor = new Color(0.16f, 0.18f, 0.20f, 1f);

        Transform _root;
        Transform _start;
        Transform _end;
        Transform _circleCenter;
        Material _steelMat, _edgeMat, _supportMat, _clampMat, _doorPaintMat, _glassMat, _bareMat, _rubberMat, _chalkMat;
        Vector3[] _pathPoints;
        Vector3 _pathNormal = Vector3.up;
        readonly System.Collections.Generic.List<Mesh> _generatedMeshes = new System.Collections.Generic.List<Mesh>();
        int _workpieceLayer;
        float _referenceTopY;
        Vector3 _referenceCenter;

        public Transform CurrentRoot => _root;
        public Vector3 WorkCenter => _referenceCenter;
        public float WorkTopY => _referenceTopY;
        public float PipeRotationDegrees { get; private set; }

        public bool IndexPipe(float degrees)
        {
            if (_root == null || _circleCenter == null || Seam == null || Seam.Shape != SeamShape.Circle) return false;
            Vector3 center = _circleCenter.position;
            foreach (Transform part in _root)
            {
                if (part.name.StartsWith("Pipe_", System.StringComparison.Ordinal) ||
                    part.name.StartsWith("PipeCut_", System.StringComparison.Ordinal))
                    part.RotateAround(center, Seam.CircleAxis.normalized, degrees);
            }
            Seam.RotateCircleSamples(degrees);
            PipeRotationDegrees = Mathf.Repeat(PipeRotationDegrees + degrees, 360f);
            Physics.SyncTransforms();
            return true;
        }

        void Awake()
        {
            ResolveReferences();
            ResolveReferenceSurface();
        }

        void Start()
        {
            if (BuildOnStart) BuildById(InitialOrderId);
        }

        void ResolveReferences()
        {
            if (Seam == null) Seam = FindObjectOfType<WeldSeam>();
            if (LegacyChapa == null)
            {
                GameObject go = GameObject.Find("Chapa");
                if (go != null) LegacyChapa = go.transform;
            }
        }

        void ResolveReferenceSurface()
        {
            ResolveReferences();
            _workpieceLayer = LegacyChapa != null ? LegacyChapa.gameObject.layer : gameObject.layer;

            if (CustomOrigin != null)
            {
                _referenceCenter = CustomOrigin.position;
                _referenceTopY = CustomOrigin.position.y;
                return;
            }

            if (LegacyChapa != null)
            {
                Renderer r = LegacyChapa.GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    _referenceCenter = r.bounds.center;
                    _referenceTopY = r.bounds.max.y;
                    return;
                }
                _referenceCenter = LegacyChapa.position;
                _referenceTopY = LegacyChapa.position.y;
                return;
            }

            _referenceCenter = transform.position;
            _referenceTopY = transform.position.y;
        }

        public void BuildById(string id)
        {
            BuildFor(WorkOrder.ById(id));
        }

        public void BuildFor(WorkOrder order)
        {
            if (order == null) return;
            PipeRotationDegrees = 0f;
            ResolveReferenceSurface();
            ClearGenerated();
            BuildMaterials();

            GameObject rootGo = new GameObject("TrainingWorkpieceV5_" + order.Id);
            _root = rootGo.transform;
            _root.SetParent(transform, true);
            _root.position = Vector3.zero;
            _root.rotation = Quaternion.identity;

            if (HideLegacyChapa && LegacyChapa != null)
                LegacyChapa.gameObject.SetActive(false);

            switch (order.Joint)
            {
                case JointType.BeadOnPlate: BuildBeadOnPlate(order); break;
                case JointType.ButtJoint:   BuildButtJoint(order); break;
                case JointType.FilletT:     BuildTJoint(order); break;
                case JointType.LapJoint:    BuildLapJoint(order); break;
                case JointType.PipeButt:    BuildPipe(order); break;
                case JointType.BracketFillet: BuildBracket(order); break;
                case JointType.DoorLap:     BuildDoor(order); break;
                case JointType.StarPlate:   BuildStar(order); break;
                default:                    BuildBeadOnPlate(order); break;
            }

            ConfigureSeam(order);
        }

        void BuildBeadOnPlate(WorkOrder o)
        {
            float t = Mathf.Max(0.002f, o.ThicknessMm * 0.001f);
            Vector3 c = new Vector3(_referenceCenter.x, _referenceTopY - t * 0.5f, _referenceCenter.z);
            MakeBox("Plate_N1", c, new Vector3(PlateLength, t, PlateWidth), _steelMat, true);
            MakeLineMarkers(o.SeamLengthM, new Vector3(_referenceCenter.x, _referenceTopY + 0.0015f, _referenceCenter.z));
        }

        void BuildButtJoint(WorkOrder o)
        {
            float t = Mathf.Max(0.002f, o.ThicknessMm * 0.001f);
            float halfW = (PlateWidth - ButtGap) * 0.25f;
            float zOff = halfW + ButtGap * 0.5f;
            float y = _referenceTopY - t * 0.5f;

            MakeBox("ButtPlate_A", new Vector3(_referenceCenter.x, y, _referenceCenter.z - zOff),
                new Vector3(PlateLength, t, halfW * 2f), _steelMat, true);
            MakeBox("ButtPlate_B", new Vector3(_referenceCenter.x, y, _referenceCenter.z + zOff),
                new Vector3(PlateLength, t, halfW * 2f), _steelMat, true);
            // Raiz didactica de la junta, ligeramente hundida. Da una superficie
            // soldable al centro del hueco, igual que la raiz simplificada del caño.
            MakeBox("Butt_Root", new Vector3(_referenceCenter.x, _referenceTopY - 0.002f, _referenceCenter.z),
                new Vector3(PlateLength, 0.002f, ButtGap), _edgeMat, true);
            MakeLineMarkers(o.SeamLengthM, new Vector3(_referenceCenter.x, _referenceTopY + 0.0015f, _referenceCenter.z));
        }

        void BuildTJoint(WorkOrder o)
        {
            float t = Mathf.Max(0.004f, o.ThicknessMm * 0.001f);
            float baseY = _referenceTopY - t * 0.5f;
            MakeBox("T_Base", new Vector3(_referenceCenter.x, baseY, _referenceCenter.z),
                new Vector3(PlateLength, t, PlateWidth), _steelMat, true);

            float verticalHeight = 0.085f;
            MakeBox("T_Vertical", new Vector3(_referenceCenter.x, _referenceTopY + verticalHeight * 0.5f, _referenceCenter.z),
                new Vector3(PlateLength, verticalHeight, t), _steelMat, true);

            // Con avance +X, el angulo de trabajo +45 grados apunta el mango
            // hacia -Z. Soldar ese lado evita atravesar la chapa vertical.
            float seamZ = _referenceCenter.z - t * 0.55f;
            MakeLineMarkers(o.SeamLengthM, new Vector3(_referenceCenter.x, _referenceTopY + 0.002f, seamZ));
        }

        void BuildLapJoint(WorkOrder o)
        {
            float t = Mathf.Max(0.0015f, o.ThicknessMm * 0.001f);
            float baseY = _referenceTopY - t * 0.5f;
            MakeBox("Lap_Bottom", new Vector3(_referenceCenter.x, baseY, _referenceCenter.z),
                new Vector3(PlateLength, t, PlateWidth), _steelMat, true);

            float upperW = PlateWidth * 0.58f;
            float upperZ = _referenceCenter.z + (PlateWidth - upperW) * 0.25f;
            MakeBox("Lap_Upper", new Vector3(_referenceCenter.x, _referenceTopY + t * 0.5f, upperZ),
                new Vector3(PlateLength * 0.92f, t, upperW), _steelMat, true);

            float seamZ = upperZ - upperW * 0.5f;
            MakeLineMarkers(o.SeamLengthM, new Vector3(_referenceCenter.x, _referenceTopY + t + 0.0015f, seamZ));
        }

        void BuildPipe(WorkOrder o)
        {
            float r = Mathf.Max(0.025f, o.PipeRadiusM);
            // Apoyado sobre la antigua superficie para mantenerlo dentro del volumen util del Panda.
            Vector3 center = new Vector3(_referenceCenter.x, _referenceTopY + r + 0.012f, _referenceCenter.z);
            float xOff = PipeGap * 0.5f + PipeSectionLength * 0.5f;

            MakePipeSection("Pipe_Left", center + Vector3.left * xOff, r, PipeSectionLength);
            MakePipeSection("Pipe_Right", center + Vector3.right * xOff, r, PipeSectionLength);
            // Raiz simplificada de la junta: sin ella el raycast radial cae en el
            // hueco entre tramos, aunque la costura este a la distancia correcta.
            GameObject joint = MakePipeSection("Pipe_JointRoot", center, r, PipeGap);
            joint.GetComponent<Renderer>().sharedMaterial = _edgeMat;
            MakePipeCut("PipeCut_Left", center + Vector3.left * (PipeGap * 0.5f + 0.0007f), r * PipeInnerRatio);
            MakePipeCut("PipeCut_Right", center + Vector3.right * (PipeGap * 0.5f + 0.0007f), r * PipeInnerRatio);
            MakePipeSupport("PipeSupport_Left", center + Vector3.left * (PipeSectionLength * 0.58f), r);
            MakePipeSupport("PipeSupport_Right", center + Vector3.right * (PipeSectionLength * 0.58f), r);

            GameObject cg = new GameObject("SeamCircleCenterV5");
            cg.transform.SetParent(_root, true);
            cg.transform.position = center;
            _circleCenter = cg.transform;
        }

        // Mensula: base sobre la mesa, placa vertical del lado del robot y dos cartelas.
        // Las juntas miran al puesto del operario para que se vean desde la vista principal.
        void BuildBracket(WorkOrder o)
        {
            float t = BracketThickness, top = _referenceTopY;
            Vector3 c = _referenceCenter + BracketShift;
            float face = c.x - BracketPlateOffset;           // cara de la placa vertical que mira al operario
            float half = GussetSpacing * 0.5f;
            MakeBox("Bracket_Base", new Vector3(c.x, top - t * 0.5f, c.z), new Vector3(BracketBaseLength, t, BracketWidth), _steelMat, true);
            MakeBox("Bracket_Plate", new Vector3(face - t * 0.5f, top + BracketPlateHeight * 0.5f, c.z),
                new Vector3(t, BracketPlateHeight, BracketWidth), _steelMat, true);
            MakeGusset("Bracket_GussetL", new Vector3(face, top, c.z - half));
            MakeGusset("Bracket_GussetR", new Vector3(face, top, c.z + half));

            float inside = half - GussetThickness * 0.5f;      // cara interior de cada cartela (visible desde el operador)
            float inner = half - GussetThickness * 0.5f - 0.014f; // margen para la boquilla junto a las cartelas
            Vector3 up = Vector3.up;
            switch (o.SeamIndex)
            {
                // Cartelas: cara interior, desde la placa hacia la punta de la cartela. Con 10 grados de arrastre
                // el cuerpo de la torcha se inclina hacia la punta y no choca con la placa vertical.
                case 1: SetSeam(new Vector3(face + 0.012f, top, c.z - inside), new Vector3(face + GussetLeg - 0.010f, top, c.z - inside), (up + Vector3.forward).normalized); break;
                case 2: SetSeam(new Vector3(face + 0.012f, top, c.z + inside), new Vector3(face + GussetLeg - 0.010f, top, c.z + inside), (up + Vector3.back).normalized); break;
                default: SetSeam(new Vector3(face, top, c.z + inner), new Vector3(face, top, c.z - inner), (up + Vector3.right).normalized); break;
            }

            // Puntos de armado en los extremos de las juntas y prensas del dispositivo: solo visuales.
            Vector3[] tacks = {
                new Vector3(face, top, c.z + inner + 0.004f), new Vector3(face, top, c.z - inner - 0.004f),
                new Vector3(face + GussetLeg - 0.004f, top, c.z - inside), new Vector3(face + GussetLeg - 0.004f, top, c.z + inside) };
            foreach (Vector3 p in tacks)
            {
                GameObject tack = MakeBox("Bracket_Tack", p, new Vector3(0.007f, 0.004f, 0.007f), _edgeMat, false);
                tack.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
            }
            for (int side = -1; side <= 1; side += 2)
                MakeClamp(new Vector3(c.x + BracketBaseLength * 0.5f - 0.025f, top, c.z + side * (BracketWidth * 0.5f - 0.03f)));
        }

        // Estrella de 5 puntas marcada con tiza sobre una chapa plana, con "UNCUYO" grabado debajo.
        // Contorno sin cruces (10 tramos): esquinas cerradas, sin superponer pasadas.
        void BuildStar(WorkOrder order)
        {
            float t = Mathf.Max(0.002f, order.ThicknessMm * 0.001f);
            Vector3 center = new Vector3(_referenceCenter.x, _referenceTopY, _referenceCenter.z);
            MakeBox("Plate_E1", center - Vector3.up * (t * 0.5f), new Vector3(0.22f, t, 0.17f), _steelMat, true);
            // Marco de la estrella: "arriba" hacia el fondo (-x), como la puerta.
            Quaternion frame = Quaternion.LookRotation(Vector3.up, Vector3.left);
            Vector3 At(float across, float rise, float lift) => center + frame * new Vector3(across, rise, lift);
            const float outer = 0.045f, inner = 0.019f, lift = 0.0015f;
            var corners = new Vector2[10];
            for (int k = 0; k < 10; k++)
            {
                float a = (90f + 36f * k) * Mathf.Deg2Rad, rad = k % 2 == 0 ? outer : inner;
                corners[k] = new Vector2(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad);
            }
            var path = new System.Collections.Generic.List<Vector3>();
            for (int k = 0; k < 10; k++) path.Add(At(corners[k].x, corners[k].y, lift));
            // Cierra casi en la punta de arriba: 6 mm de luz para no repasar el arranque.
            Vector2 last = corners[9], first = corners[0];
            Vector2 close = first - (first - last).normalized * 0.006f;
            path.Add(At(close.x, close.y, lift));
            _pathPoints = path.ToArray();
            _pathNormal = Vector3.up;
            SetSeam(path[0], path[path.Count - 1], Vector3.up);

            // Trazo de tiza (sin colisionador) sobre cada tramo.
            for (int k = 0; k < 10; k++)
            {
                Vector3 a = At(corners[k].x, corners[k].y, 0.0002f), b = At(corners[(k + 1) % 10].x, corners[(k + 1) % 10].y, 0.0002f);
                MakeBox("Star_Chalk", (a + b) * 0.5f, new Vector3(0.0025f, 0.0004f, (b - a).magnitude + 0.002f), _chalkMat, false)
                    .transform.rotation = Quaternion.LookRotation(b - a, Vector3.up);
            }

            // "UNCUYO" grabado debajo de la estrella, legible desde arriba.
            var label = new GameObject("Star_Label") { layer = _workpieceLayer };
            label.transform.SetParent(_root, true);
            label.transform.SetPositionAndRotation(At(0f, -outer - 0.03f, 0.0004f), Quaternion.LookRotation(Vector3.down, Vector3.left));
            var text = label.AddComponent<TextMesh>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null) { text.font = font; label.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
            text.text = "UNCUYO";
            text.fontSize = 64;
            text.characterSize = 0.0045f;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = new Color(0.10f, 0.12f, 0.16f);
        }

        void BuildDoor(WorkOrder order)
        {
            // Soporte inclinado: la cara de soldadura queda dentro del rango angular del Panda.
            Vector3 origin = new Vector3(_referenceCenter.x + 0.035f, _referenceTopY + 0.014f, _referenceCenter.z);
            Vector3 normal = Quaternion.AngleAxis(-24f, Vector3.forward) * Vector3.up;
            Vector3 uphill = Vector3.Cross(Vector3.forward, normal).normalized;
            Quaternion rotation = Quaternion.LookRotation(normal, uphill);
            Vector3 At(float across, float rise, float depth = 0f) => origin + rotation * new Vector3(across, rise, depth);

            void Panel(string name, float across, float rise, float depth, Vector3 size, Material material, bool collider)
            {
                MakeBox(name, At(across, rise, depth), size, material, collider).transform.rotation = rotation;
            }

            void Bar(string name, Vector2 from, Vector2 to, float depth, Vector2 section, Material material, bool collider)
            {
                Vector3 a = At(from.x, from.y, depth), b = At(to.x, to.y, depth);
                GameObject bar = MakeBox(name, (a + b) * 0.5f,
                    new Vector3(section.x, (b - a).magnitude + section.x * 0.4f, section.y), material, collider);
                bar.transform.rotation = Quaternion.LookRotation(normal, b - a);
            }

            // Carroceria: chapa con caras planas, ventanilla con vidrio, burletes, bisagras y moldura.
            Vector2[] skin =
            {
                new Vector2(-0.25f, 0f), new Vector2(0.23f, 0f), new Vector2(0.28f, 0.035f),
                new Vector2(0.28f, 0.22f), new Vector2(-0.28f, 0.22f), new Vector2(-0.28f, 0.04f)
            };
            MakeOutlinePiece("Door_Skin", skin, 0.016f, 0f, origin, rotation, _doorPaintMat, true);
            Vector2[] window = { new Vector2(-0.255f, 0.222f), new Vector2(-0.158f, 0.368f), new Vector2(0.192f, 0.368f), new Vector2(0.255f, 0.222f) };
            MakeOutlinePiece("Door_Glass", window, 0.004f, -0.004f, origin, rotation, _glassMat, false);
            Vector2 wf = new Vector2(-0.27f, 0.22f), wt0 = new Vector2(-0.16f, 0.38f), wt1 = new Vector2(0.20f, 0.38f), wr = new Vector2(0.27f, 0.22f);
            Bar("Door_WindowFront", wf, wt0, 0f, new Vector2(0.024f, 0.022f), _doorPaintMat, true);
            Bar("Door_WindowTop", wt0, wt1, 0f, new Vector2(0.024f, 0.022f), _doorPaintMat, true);
            Bar("Door_WindowRear", wt1, wr, 0f, new Vector2(0.024f, 0.022f), _doorPaintMat, true);
            Vector2 inset = new Vector2(0f, -0.013f);
            Bar("Door_SealTop", wt0 + inset, wt1 + inset, -0.002f, new Vector2(0.006f, 0.012f), _rubberMat, false);
            Panel("Door_WindowSill", 0f, 0.216f, 0.006f, new Vector3(0.53f, 0.014f, 0.015f), _rubberMat, true);
            Panel("Door_BeltChrome", 0f, 0.222f, 0.012f, new Vector3(0.53f, 0.004f, 0.004f), _bareMat, false);
            Bar("Door_CharacterLine", new Vector2(-0.27f, 0.060f), new Vector2(0.27f, 0.072f), 0.0006f, new Vector2(0.004f, 0.0012f), _edgeMat, false);
            Panel("Door_Handle", 0.19f, 0.171f, 0.011f, new Vector3(0.095f, 0.021f, 0.020f), _edgeMat, true);
            Panel("Door_HandleInsert", 0.19f, 0.174f, 0.022f, new Vector3(0.067f, 0.008f, 0.004f), _bareMat, false);
            Panel("Door_Lock", 0.252f, 0.171f, 0.004f, new Vector3(0.012f, 0.012f, 0.008f), _bareMat, false);
            for (int i = 0; i < 2; i++)
                Panel("Door_Hinge", -0.288f, i == 0 ? 0.06f : 0.17f, -0.008f, new Vector3(0.018f, 0.036f, 0.022f), _edgeMat, false);
            for (int i = -1; i <= 1; i++)
                Panel("Door_Drain", i * 0.15f, 0.007f, 0.0004f, new Vector3(0.018f, 0.004f, 0.0008f), _rubberMat, false);

            // Zona amolada a metal desnudo y parche con esquinas redondeadas, punteado arriba.
            MakeOutlinePiece("Door_GroundZone", RoundedRect(-0.076f, 0.076f, 0.100f, 0.202f, 0.030f, 0.008f, 6),
                0.0003f, 0.0004f, origin, rotation, _bareMat, false);
            float t = order.ThicknessMm * 0.001f;
            MakeOutlinePiece("Door_OverlapPatch", RoundedRect(-0.060f, 0.060f, 0.115f, 0.190f, 0.020f, 0.004f, 8),
                t, t, origin, rotation, _steelMat, false); // 2 mm: sin colisionador, la boquilla no se traba en el borde
            for (int side = -1; side <= 1; side += 2)
            {
                GameObject tack = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                tack.name = "Door_Tack";
                SafeDestroy(tack.GetComponent<Collider>());
                tack.transform.SetParent(_root, true);
                tack.transform.SetPositionAndRotation(At(side * 0.0605f, 0.187f, t), rotation);
                tack.transform.localScale = new Vector3(0.008f, 0.006f, 0.004f);
                tack.GetComponent<Renderer>().sharedMaterial = _edgeMat;
            }

            // Recorrido en U: baja por la izquierda, curva, borde inferior, curva y sube por la derecha.
            var path = new System.Collections.Generic.List<Vector3>();
            const float off = 0.001f, r = 0.020f + off, xs = 0.060f + off, yTop = 0.180f;
            path.Add(At(-xs, yTop, off));
            for (int i = 0; i <= 8; i++)
            {
                float a = Mathf.Lerp(180f, 270f, i / 8f) * Mathf.Deg2Rad;
                path.Add(At(-0.040f + r * Mathf.Cos(a), 0.135f + r * Mathf.Sin(a), off));
            }
            for (int i = 0; i <= 8; i++)
            {
                float a = Mathf.Lerp(270f, 360f, i / 8f) * Mathf.Deg2Rad;
                path.Add(At(0.040f + r * Mathf.Cos(a), 0.135f + r * Mathf.Sin(a), off));
            }
            path.Add(At(xs, yTop, off));
            _pathPoints = path.ToArray();
            _pathNormal = normal;
            SetSeam(path[0], path[path.Count - 1], normal);

            for (int side = -1; side <= 1; side += 2)
            {
                float across = side * 0.20f;
                Vector3 foot = At(across, 0.04f);
                foot.y = _referenceTopY - 0.003f;
                MakeBox("Door_StandFoot", foot, new Vector3(0.17f, 0.010f, 0.059f), _supportMat, true);
                Vector3 brace = At(across, 0.105f, -0.014f);
                float height = brace.y - _referenceTopY;
                MakeBox("Door_StandBrace", new Vector3(brace.x, _referenceTopY + height * 0.5f, brace.z),
                    new Vector3(0.026f, height, 0.034f), _supportMat, true);
                MakeClamp(new Vector3(foot.x - 0.07f, _referenceTopY + 0.002f, foot.z));
            }
        }

        static Vector2[] RoundedRect(float x0, float x1, float y0, float y1, float rBottom, float rTop, int segs)
        {
            var pts = new System.Collections.Generic.List<Vector2>();
            void Corner(float cx, float cy, float r, float a0)
            {
                for (int i = 0; i <= segs; i++)
                {
                    float a = (a0 + 90f * i / segs) * Mathf.Deg2Rad;
                    pts.Add(new Vector2(cx + r * Mathf.Cos(a), cy + r * Mathf.Sin(a)));
                }
            }
            Corner(x0 + rBottom, y0 + rBottom, rBottom, 180f);
            Corner(x1 - rBottom, y0 + rBottom, rBottom, 270f);
            Corner(x1 - rTop, y1 - rTop, rTop, 0f);
            Corner(x0 + rTop, y1 - rTop, rTop, 90f);
            return pts.ToArray();
        }

        // Prisma convexo de caras planas (normales separadas): aristas nitidas, sin sombreado "inflado".
        GameObject MakeOutlinePiece(string name, Vector2[] outline, float depth, float front,
            Vector3 origin, Quaternion rotation, Material mat, bool collider)
        {
            var verts = new System.Collections.Generic.List<Vector3>();
            var norms = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            Vector2 c = Vector2.zero;
            foreach (Vector2 p in outline) c += p;
            c /= outline.Length;
            void Tri(int a, int b, int d, Vector3 want)
            {
                Vector3 n = Vector3.Cross(verts[b] - verts[a], verts[d] - verts[a]);
                tris.AddRange(Vector3.Dot(n, want) >= 0f ? new[] { a, b, d } : new[] { a, d, b });
            }
            int count = outline.Length;
            for (int face = 0; face < 2; face++)
            {
                float z = face == 0 ? front : front - depth;
                Vector3 n = face == 0 ? Vector3.forward : Vector3.back;
                int k = verts.Count;
                for (int i = 0; i < count; i++) { verts.Add(new Vector3(outline[i].x, outline[i].y, z)); norms.Add(n); }
                for (int i = 1; i < count - 1; i++) Tri(k, k + i, k + i + 1, n);
            }
            for (int i = 0; i < count; i++)
            {
                Vector2 p = outline[i], q = outline[(i + 1) % count], e = q - p;
                Vector3 n = new Vector3(e.y, -e.x, 0f).normalized;
                if (Vector2.Dot(new Vector2(n.x, n.y), (p + q) * 0.5f - c) < 0f) n = -n;
                int k = verts.Count;
                verts.Add(new Vector3(p.x, p.y, front)); verts.Add(new Vector3(q.x, q.y, front));
                verts.Add(new Vector3(q.x, q.y, front - depth)); verts.Add(new Vector3(p.x, p.y, front - depth));
                for (int j = 0; j < 4; j++) norms.Add(n);
                Tri(k, k + 1, k + 2, n); Tri(k, k + 2, k + 3, n);
            }
            var mesh = new Mesh { name = name + "_Mesh" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
            var go = new GameObject(name) { layer = _workpieceLayer };
            go.transform.SetParent(_root, true);
            go.transform.SetPositionAndRotation(origin, rotation);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.convex = true;
                mc.sharedMesh = mesh;
            }
            _generatedMeshes.Add(mesh);
            return go;
        }

        void SetSeam(Vector3 start, Vector3 end, Vector3 normal)
        {
            Vector3 dir = (end - start).normalized;
            _start = MakeMarker("SeamStartV5", start);
            _end = MakeMarker("SeamEndV5", end);
            _start.rotation = _end.rotation = Quaternion.LookRotation(dir, normal);
        }

        // Cartela triangular (prisma) con un cateto sobre la base y otro contra la placa vertical.
        void MakeGusset(string name, Vector3 corner)
        {
            float l = GussetLeg, h = GussetThickness * 0.5f;
            Vector3[] f = { new Vector3(0f, 0f, -h), new Vector3(l, 0f, -h), new Vector3(0f, l, -h) };
            Vector3[] b = { new Vector3(0f, 0f, h), new Vector3(l, 0f, h), new Vector3(0f, l, h) };
            var verts = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            void Quad(Vector3 a, Vector3 bb, Vector3 cc, Vector3 d)
            {
                int i = verts.Count; verts.Add(a); verts.Add(bb); verts.Add(cc); verts.Add(d);
                tris.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            void Tri(Vector3 a, Vector3 bb, Vector3 cc)
            {
                int i = verts.Count; verts.Add(a); verts.Add(bb); verts.Add(cc);
                tris.AddRange(new[] { i, i + 1, i + 2 });
            }
            Tri(f[0], f[2], f[1]); Tri(b[0], b[1], b[2]);
            Quad(f[0], f[1], b[1], b[0]); Quad(f[1], f[2], b[2], b[1]); Quad(f[2], f[0], b[0], b[2]);
            Mesh mesh = new Mesh { name = name + "_Mesh" };
            mesh.SetVertices(verts); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            GameObject go = new GameObject(name);
            go.layer = _workpieceLayer;
            go.transform.SetParent(_root, true);
            go.transform.position = corner;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = _steelMat;
            MeshCollider collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.convex = true;
            _generatedMeshes.Add(mesh);
        }

        // Prensa de fijacion: cuerpo, brazo y tope de goma apretando la base.
        void MakeClamp(Vector3 contact)
        {
            MakeBox("Clamp_Body", contact + new Vector3(0.035f, 0.012f, 0f), new Vector3(0.03f, 0.024f, 0.022f), _clampMat, false);
            MakeBox("Clamp_Arm", contact + new Vector3(0.012f, 0.03f, 0f), new Vector3(0.05f, 0.008f, 0.012f), _clampMat, false);
            MakeBox("Clamp_Handle", contact + new Vector3(0.055f, 0.045f, 0f), new Vector3(0.012f, 0.045f, 0.012f), _edgeMat, false)
                .transform.rotation = Quaternion.Euler(0f, 0f, -35f);
            MakeBox("Clamp_Pad", contact + new Vector3(-0.012f, 0.016f, 0f), new Vector3(0.012f, 0.022f, 0.012f), _edgeMat, false);
        }

        void MakeLineMarkers(float seamLength, Vector3 center)
        {
            float len = Mathf.Clamp(seamLength > 0f ? seamLength : 0.20f, 0.08f, PlateLength * 0.88f);
            Vector3 half = (WeldTowardRobot ? Vector3.right : Vector3.left) * len * 0.5f;
            _start = MakeMarker("SeamStartV5", center + half);
            _end   = MakeMarker("SeamEndV5", center - half);
        }

        Transform MakeMarker(string name, Vector3 p)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(_root, true);
            go.transform.position = p;
            go.transform.rotation = Quaternion.identity;
            return go.transform;
        }

        void ConfigureSeam(WorkOrder o)
        {
            if (Seam == null) return;

            Seam.Shape = o.Shape;
            Seam.ThicknessMm = o.ThicknessMm;
            Seam.IdealTravelAngle = o.IdealTravelAngle;
            // Invertir el avance invierte el lado (n x t): mismo lado fisico de inclinacion.
            Seam.ReverseWorkSide = o.Shape == SeamShape.Line && WeldTowardRobot && o.Joint != JointType.BracketFillet && o.Joint != JointType.DoorLap;
            Seam.IdealWorkAngle = Seam.ReverseWorkSide ? -o.IdealWorkAngle : o.IdealWorkAngle;
            Seam.AngleToleranceDeg = o.AngleToleranceDeg;
            // Recorridos largos con curvas o puntas (puerta, estrella): algo de margen y control de altura al ejecutar.
            Seam.Leniency = o.Joint == JointType.DoorLap || o.Joint == JointType.StarPlate ? 1.3f : 1f;

            if (o.Shape == SeamShape.Circle)
            {
                Seam.CircleCenter = _circleCenter;
                Seam.CircleAxis = Vector3.right;
                Seam.CircleRadius = o.PipeRadiusM;
                Seam.Samples = Mathf.Max(2, CircleSamples);
            }
            else if (o.Shape == SeamShape.Path)
            {
                Seam.PathPoints = _pathPoints;
                Seam.PathNormal = _pathNormal;
                Seam.Samples = Mathf.Max(2, PathSamples);
            }
            else
            {
                Seam.Start = _start;
                Seam.End = _end;
                Seam.Samples = Mathf.Max(2, LineSamples);
            }
            Seam.Build();
        }

        void BuildMaterials()
        {
            if (_steelMat != null) return;
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Diffuse");
            if (sh == null) return;

            _steelMat = new Material(sh); _steelMat.name = "V5_Steel"; _steelMat.color = SteelColor;
            _edgeMat = new Material(sh); _edgeMat.name = "V5_DarkEdge"; _edgeMat.color = EdgeColor;
            _supportMat = new Material(sh); _supportMat.name = "V5_Support"; _supportMat.color = SupportColor;
            _clampMat = new Material(sh); _clampMat.name = "V5_Clamp"; _clampMat.color = new Color(0.62f, 0.10f, 0.08f);

            if (_steelMat.HasProperty("_Metallic")) _steelMat.SetFloat("_Metallic", 0.70f);
            if (_steelMat.HasProperty("_Glossiness")) _steelMat.SetFloat("_Glossiness", 0.30f);
            if (_supportMat.HasProperty("_Metallic")) _supportMat.SetFloat("_Metallic", 0.55f);
            if (_supportMat.HasProperty("_Glossiness")) _supportMat.SetFloat("_Glossiness", 0.20f);
            Material Mat(string n, Color col, float metallic, float gloss)
            {
                var m = new Material(sh) { name = n, color = col };
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                return m;
            }
            _doorPaintMat = Mat("V5_DoorPaint", new Color(0.05f, 0.22f, 0.42f), 0.35f, 0.78f);
            _glassMat = Mat("V5_DoorGlass", new Color(0.04f, 0.06f, 0.08f), 0.6f, 0.95f);
            _bareMat = Mat("V5_BareSteel", new Color(0.78f, 0.79f, 0.80f), 0.9f, 0.55f);
            _rubberMat = Mat("V5_Rubber", new Color(0.03f, 0.03f, 0.035f), 0f, 0.25f);
            _chalkMat = Mat("V5_Chalk", new Color(0.92f, 0.92f, 0.88f), 0f, 0.05f);
        }

        GameObject MakeBox(string name, Vector3 pos, Vector3 scale, Material mat, bool collider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = _workpieceLayer;
            go.transform.SetParent(_root, true);
            go.transform.position = pos;
            go.transform.localScale = scale;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            if (!collider)
            {
                Collider c = go.GetComponent<Collider>();
                if (c != null) SafeDestroy(c);
            }
            return go;
        }

        GameObject MakePipeSection(string name, Vector3 pos, float radius, float length)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.layer = _workpieceLayer;
            go.transform.SetParent(_root, true);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            go.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
            Renderer rr = go.GetComponent<Renderer>();
            if (rr != null && _steelMat != null) rr.sharedMaterial = _steelMat;
            // Cylinder trae CapsuleCollider: su silueta no coincide con los extremos.
            Collider old = go.GetComponent<Collider>();
            if (old != null) { old.enabled = false; SafeDestroy(old); }
            MeshCollider surface = go.AddComponent<MeshCollider>();
            surface.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
            surface.convex = false;
            return go;
        }

        void MakePipeCut(string name, Vector3 pos, float radius)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.layer = _workpieceLayer;
            go.transform.SetParent(_root, true);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            go.transform.localScale = new Vector3(radius * 2f, 0.0005f, radius * 2f);
            Renderer rr = go.GetComponent<Renderer>();
            if (rr != null && _edgeMat != null) rr.sharedMaterial = _edgeMat;
            Collider c = go.GetComponent<Collider>();
            if (c != null) SafeDestroy(c);
        }

        void MakePipeSupport(string name, Vector3 pipeCenter, float radius)
        {
            Vector3 pos = new Vector3(pipeCenter.x, pipeCenter.y - radius - 0.04f, pipeCenter.z);
            MakeBox(name, pos, new Vector3(0.07f, 0.08f, 0.15f), _supportMat, false);
        }

        public void ClearGenerated()
        {
            if (_root == null) return;
            _root.gameObject.SetActive(false);
            SafeDestroy(_root.gameObject);
            _root = null;
            _start = _end = _circleCenter = null;
            foreach (Mesh mesh in _generatedMeshes) if (mesh != null) SafeDestroy(mesh);
            _generatedMeshes.Clear();
        }

        void OnDestroy()
        {
            if (_steelMat != null) SafeDestroy(_steelMat);
            if (_edgeMat != null) SafeDestroy(_edgeMat);
            if (_supportMat != null) SafeDestroy(_supportMat);
            if (_clampMat != null) SafeDestroy(_clampMat);
            if (_doorPaintMat != null) SafeDestroy(_doorPaintMat);
            if (_glassMat != null) SafeDestroy(_glassMat);
            if (_bareMat != null) SafeDestroy(_bareMat);
            if (_rubberMat != null) SafeDestroy(_rubberMat);
            if (_chalkMat != null) SafeDestroy(_chalkMat);
            foreach (Mesh mesh in _generatedMeshes) if (mesh != null) SafeDestroy(mesh);
        }

        static void SafeDestroy(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
