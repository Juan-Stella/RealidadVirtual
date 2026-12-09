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
        Material _steelMat, _edgeMat, _supportMat, _clampMat, _doorPaintMat;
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

            void FrameBar(string name, Vector2 from, Vector2 to)
            {
                Vector3 a = At(from.x, from.y), b = At(to.x, to.y);
                GameObject bar = MakeBox(name, (a + b) * 0.5f,
                    new Vector3(0.024f, (b - a).magnitude + 0.01f, 0.022f), _doorPaintMat, true);
                bar.transform.rotation = Quaternion.LookRotation(normal, b - a);
            }

            Vector2[] skin =
            {
                new Vector2(-0.25f, 0f), new Vector2(0.23f, 0f), new Vector2(0.28f, 0.035f),
                new Vector2(0.28f, 0.22f), new Vector2(-0.28f, 0.22f), new Vector2(-0.28f, 0.04f)
            };
            MakeDoorSkin(origin, rotation, skin);
            FrameBar("Door_WindowFront", new Vector2(-0.27f, 0.22f), new Vector2(-0.16f, 0.38f));
            FrameBar("Door_WindowTop", new Vector2(-0.16f, 0.38f), new Vector2(0.20f, 0.38f));
            FrameBar("Door_WindowRear", new Vector2(0.20f, 0.38f), new Vector2(0.27f, 0.22f));
            Panel("Door_WindowSill", 0f, 0.216f, 0.006f, new Vector3(0.53f, 0.014f, 0.015f), _edgeMat, true);
            Panel("Door_Handle", 0.19f, 0.171f, 0.011f, new Vector3(0.095f, 0.021f, 0.020f), _edgeMat, true);
            Panel("Door_HandleInsert", 0.19f, 0.174f, 0.022f, new Vector3(0.067f, 0.008f, 0.004f), _steelMat, false);

            float patchThickness = order.ThicknessMm * 0.001f;
            const float patchLowerEdge = 0.143f;
            const float patchHeight = 0.050f;
            Panel("Door_OverlapPatch", 0f, patchLowerEdge + patchHeight * 0.5f, patchThickness * 0.5f,
                new Vector3(order.SeamLengthM + 0.035f, patchHeight, patchThickness), _steelMat, true);
            float halfSeam = order.SeamLengthM * 0.5f;
            SetSeam(At(-halfSeam, patchLowerEdge - 0.001f, 0.001f),
                At(halfSeam, patchLowerEdge - 0.001f, 0.001f), normal);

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
            }
        }

        void MakeDoorSkin(Vector3 origin, Quaternion rotation, Vector2[] outline)
        {
            const float shellDepth = 0.016f;
            int count = outline.Length;
            var vertices = new Vector3[count * 2];
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 0; i < count; i++)
            {
                vertices[i] = new Vector3(outline[i].x, outline[i].y, 0f);
                vertices[i + count] = vertices[i] - Vector3.forward * shellDepth;
                int next = (i + 1) % count;
                triangles.AddRange(new[] { i, i + count, next + count, i, next + count, next });
            }
            for (int i = 1; i < count - 1; i++)
                triangles.AddRange(new[] { 0, i, i + 1, count, count + i + 1, count + i });

            var mesh = new Mesh { name = "Door_Skin_Mesh", vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var skin = new GameObject("Door_Skin") { layer = _workpieceLayer };
            skin.transform.SetParent(_root, true);
            skin.transform.SetPositionAndRotation(origin, rotation);
            skin.AddComponent<MeshFilter>().sharedMesh = mesh;
            skin.AddComponent<MeshRenderer>().sharedMaterial = _doorPaintMat;
            var collider = skin.AddComponent<MeshCollider>();
            collider.convex = true;
            collider.sharedMesh = mesh;
            _generatedMeshes.Add(mesh);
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

            if (o.Shape == SeamShape.Circle)
            {
                Seam.CircleCenter = _circleCenter;
                Seam.CircleAxis = Vector3.right;
                Seam.CircleRadius = o.PipeRadiusM;
                Seam.Samples = Mathf.Max(2, CircleSamples);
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
            _doorPaintMat = new Material(_steelMat) { name = "V5_DoorPaint", color = new Color(0.07f, 0.27f, 0.44f) };
            if (_doorPaintMat.HasProperty("_Metallic")) _doorPaintMat.SetFloat("_Metallic", 0.28f);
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
            foreach (Mesh mesh in _generatedMeshes) if (mesh != null) SafeDestroy(mesh);
        }

        static void SafeDestroy(Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
