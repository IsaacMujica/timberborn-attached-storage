using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.BaseComponentSystem;
using Timberborn.Buildings;
using Timberborn.EntitySystem;
using Timberborn.Goods;
using Timberborn.Rendering;
using Timberborn.SelectionSystem;
using Timberborn.StockpileVisualization;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// Shows what a storage holds, and how full it is, with the base game's own goods: boxes with the good's icon, logs, planks,
    /// metal, dirt or the liquid itself. The game's visualizers only fill the ground tiles of a building, so they can't be used for
    /// shelves, sight glasses and shafts. The places come from <see cref="AttachedGoodsLookSpec"/>.
    /// </summary>
    public sealed class AttachedGoodsLook : BaseComponent, IAwakableComponent, IDeletableEntity
    {
        private const float BoxSpacing = 0.26f;
        private static Mesh _box;

        private readonly GoodVisualizationSpecService _visualizations;
        private readonly GoodIconVisualizer _icons;
        private readonly MaterialHeightCutoffSetter _cutoff;
        private readonly IGoodService _goods;
        private readonly List<CombineInstance> _parts = new List<CombineInstance>();
        private (AttachedGoodsSlot Slot, int Level)[] _layers;
        private AttachedGoodsSlot[] _slots;
        private MeshRenderer _renderer;
        private Material _material;
        private Mesh _mesh;
        private GoodSpec _good;
        private int _shown;

        public AttachedGoodsLook(GoodVisualizationSpecService visualizations, GoodIconVisualizer icons, MaterialHeightCutoffSetter cutoff,
            IGoodService goods)
        {
            _visualizations = visualizations;
            _icons = icons;
            _cutoff = cutoff;
            _goods = goods;
        }

        public void Awake()
        {
            _slots = GetComponent<AttachedGoodsLookSpec>().Slots.ToArray();
            // Shelf by shelf, and on a shelf layer by layer over all its tiles.
            _layers = _slots.SelectMany(slot => Enumerable.Range(0, slot.Levels).Select(level => (Slot: slot, Level: level)))
                .OrderBy(layer => layer.Slot.Position.y).ThenBy(layer => layer.Level).ToArray();
        }

        public void DeleteEntity()
        {
            if (_mesh) UnityEngine.Object.Destroy(_mesh); // the material goes with EntityMaterials
        }

        public void Draw(string goodId, int amount, int capacity)
        {
            var good = goodId == null || !_goods.HasGood(goodId) ? null : _goods.GetGood(goodId);
            if (good != _good) Pick(good);
            if (!_material) return;
            var steps = Steps();
            var shown = AttachedRoomMath.Shown(amount, capacity, steps);
            if (shown == _shown) return;
            _shown = shown;
            _mesh.Clear();
            if (shown == 0) return;
            _parts.Clear();
            switch (_good.StockpileVisualization)
            {
                case "Liquid": Liquid((float)shown / steps); break;
                case "Dirt": Heaps(shown); break;
                default: Pieces(shown); break;
            }
            _mesh.CombineMeshes(_parts.ToArray(), true, true);
        }

        private int PerLayer => _good.StockpileVisualization == "Box" ? 9 : 4;

        private int Steps()
        {
            switch (_good.StockpileVisualization)
            {
                case "Liquid": return 50;
                case "Dirt": return _slots.Length * 10;
                default: return _layers.Length * PerLayer;
            }
        }

        private void Pick(GoodSpec good)
        {
            _good = good;
            _shown = 0;
            if (_mesh) _mesh.Clear();
            if (_material) GetComponent<EntityMaterials>().DestroyMaterial(_material);
            _material = null;
            var asset = good == null ? null : MaterialOf(good);
            if (!asset) return;
            if (!_renderer) CreateRenderer();
            _material = new Material(asset);
            _renderer.sharedMaterial = _material;
            GetComponent<EntityMaterials>().AddMaterial(_renderer.transform, _material);
            _cutoff.SetCutoff(_material, _renderer.transform.position.y - 5f); // the game's own heaps are cut off at the ground
            if (good.StockpileVisualization == "Box") _icons.ShowIcon(_material, good);
            GetComponent<HighlightableObject>()?.UpdateColorAndHighlight();
        }

        private Material MaterialOf(GoodSpec good)
        {
            if (good.StockpileVisualization == "Liquid") return good.ContainerMaterial?.Asset;
            return Visualization(good)?.Material?.Asset;
        }

        private GoodVisualizationSpec Visualization(GoodSpec good)
        {
            var id = good.StockpileVisualization;
            try
            {
                return _visualizations.GetVisualization(id, id == "Box" ? "4H" : id == "Dirt" ? "1x1" : "");
            }
            catch (KeyNotFoundException)
            {
                Debug.LogWarning($"[AttachedStorage] No stock look '{id}' for {good.Id}; its storages look empty.");
                return null;
            }
        }

        private void CreateRenderer()
        {
            var goods = new GameObject("AttachedGoods");
            goods.transform.SetParent(GetComponent<BuildingModel>().FinishedModel.transform, false);
            _mesh = new Mesh();
            goods.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = goods.AddComponent<MeshRenderer>();
            GetComponent<BuildingModel>().UpdateModelVisibility(); // it may be hidden by the layer view right now
        }

        private void Pieces(int left)
        {
            var look = Visualization(_good);
            var boxes = _good.StockpileVisualization == "Box";
            var one = boxes ? Box(look.PrimaryMesh.Asset) : look.PrimaryMesh.Asset;
            foreach (var (slot, level) in _layers)
            {
                if (left <= 0) return;
                var count = Math.Min(left, PerLayer);
                left -= count;
                var scale = slot.Size.x;
                // The game's pieces hang down from their origin.
                var place = Matrix4x4.TRS(slot.Position + Vector3.up * ((level + 1) * look.Offset.z * scale),
                    Quaternion.Euler(0f, slot.Turned ? 90f : 0f, 0f), Vector3.one * scale);
                if (!boxes && count == 4)
                {
                    Add(look.SecondaryMesh.Asset, place);
                    continue;
                }
                for (var i = 0; i < count; i++)
                {
                    var at = boxes
                        ? new Vector3((i % 3 - 1) * BoxSpacing, 0f, (i / 3 - 1) * BoxSpacing)
                        : new Vector3(0f, 0f, (i - 1.5f) * look.Offset.x);
                    Add(one, place * Matrix4x4.Translate(at));
                }
            }
        }

        private void Heaps(int left)
        {
            var heap = Visualization(_good).PrimaryMesh.Asset;
            var bounds = heap.bounds;
            foreach (var slot in _slots.OrderBy(slot => slot.Position.y))
            {
                if (left <= 0) return;
                var fill = Math.Min(left, 10) / 10f;
                left -= 10;
                var width = 0.8f * slot.Size.x;
                var scale = new Vector3(width / bounds.size.x, slot.Size.y * fill / bounds.size.y, width / bounds.size.z);
                Add(heap, Matrix4x4.TRS(slot.Position - Vector3.Scale(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), scale),
                    Quaternion.identity, scale));
            }
        }

        private void Liquid(float fill)
        {
            foreach (var slot in _slots)
            {
                Add(Cube(), Matrix4x4.TRS(slot.Position, Quaternion.identity, new Vector3(slot.Size.x, slot.Size.y * fill, slot.Size.z)));
            }
        }

        private void Add(Mesh mesh, Matrix4x4 place) => _parts.Add(new CombineInstance { mesh = mesh, transform = place });

        /// <summary>One box, made while playing from the game's column of nine: its sides shortened to a ninth, top kept.</summary>
        private static Mesh Box(Mesh column)
        {
            if (_box) return _box;
            var vertices = column.vertices;
            var normals = column.normals;
            var uv = column.uv;
            var icon = column.uv2;
            var bottom = column.bounds.min.y;
            var moved = (Vector3[])vertices.Clone();
            var movedUv = (Vector2[])uv.Clone();
            var movedIcon = (Vector2[])icon.Clone();
            for (var i = 0; i < vertices.Length; i++)
            {
                if (vertices[i].y > bottom * 0.5f) continue;
                moved[i].y = bottom / 9f;
                for (var j = 0; j < vertices.Length; j++)
                {
                    var flat = vertices[i] - vertices[j];
                    flat.y = 0f;
                    if (vertices[j].y < bottom * 0.5f || flat.sqrMagnitude > 1e-6f || Vector3.Dot(normals[i], normals[j]) < 0.9f) continue;
                    movedUv[i] = Vector2.Lerp(uv[j], uv[i], 1f / 9f);
                    if (icon.Length > 0) movedIcon[i] = Vector2.Lerp(icon[j], icon[i], 1f / 9f);
                    break;
                }
            }
            _box = UnityEngine.Object.Instantiate(column);
            _box.vertices = moved;
            _box.uv = movedUv;
            _box.uv2 = movedIcon;
            _box.RecalculateBounds();
            return _box;
        }

        private static Mesh _cube;

        /// <summary>A block of liquid one tile wide, standing on its origin.</summary>
        private static Mesh Cube()
        {
            if (_cube) return _cube;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var normal in new[] { Vector3.up, Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                var side = normal == Vector3.up ? Vector3.right : Vector3.Cross(Vector3.up, normal);
                var up = Vector3.Cross(normal, side);
                var first = vertices.Count;
                foreach (var (a, b) in new[] { (0f, 0f), (0f, 1f), (1f, 1f), (1f, 0f) })
                {
                    vertices.Add(normal * 0.5f + side * (a - 0.5f) + up * (b - 0.5f) + Vector3.up * 0.5f);
                    normals.Add(normal);
                    uv.Add(new Vector2(a, b));
                }
                triangles.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 }); // Unity: clockwise is the front
            }
            _cube = new Mesh();
            _cube.SetVertices(vertices);
            _cube.SetNormals(normals);
            _cube.SetUVs(0, uv);
            _cube.SetTriangles(triangles, 0);
            return _cube;
        }
    }
}
