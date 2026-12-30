using System;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.BuildingsReachability;
using Timberborn.Common;
using Timberborn.EntitySystem;
using Timberborn.MechanicalSystem;
using Timberborn.Persistence;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace TimberbornAttachedStorage
{
    /// <summary>
    /// A small emergency battery (Drop Weight, Spring Drum) with its back against one powered building. It gives that building
    /// only the power the grid can't, for a few hours, and recharges only from power nobody else needs. It is not part of the
    /// grid. Main thread only (Tick).
    /// </summary>
    public sealed class AttachedBattery : TickableComponent, IAwakableComponent, IFinishedStateListener, IDeletableEntity, IPersistentEntity, IPostLoadableEntity, IUnconnectedBuildingBlocker
    {
        private const int SearchEveryTicks = 25;
        private static readonly ComponentKey SaveKey = new ComponentKey("AttachedBattery");
        private static readonly PropertyKey<float> ChargeKey = new PropertyKey<float>("Charge");
        private static readonly PropertyKey<bool> EmergencyKey = new PropertyKey<bool>("EmergencyOnly");
        private readonly IBlockService _blockService;
        private readonly IDayNightCycle _dayNightCycle;
        private readonly AttachedSupplySettings _settings;
        private AttachedBatterySpec _spec;
        private BlockObject _blockObject;
        private BlockObject _hostBlock;
        private int _nominal;
        private int _ticksToSearch;
        private Transform _sinking, _rope, _pointer;
        private Vector3 _sinkingAt, _ropeAt;
        private Quaternion _pointerAt;

        public AttachedBattery(IBlockService blockService, IDayNightCycle dayNightCycle, AttachedSupplySettings settings)
        {
            _blockService = blockService;
            _dayNightCycle = dayNightCycle;
            _settings = settings;
        }

        /// <summary>The powered part of the building it feeds; null while there is none.</summary>
        public MechanicalNode Host { get; private set; }
        /// <summary>Part of its building's power it gives now, 0 to 1. Also above 0 while an idle building could start on it.</summary>
        public float Share { get; private set; }
        /// <summary>Power its building asks for now, without recharging.</summary>
        public int OwnDemand { get; private set; }
        /// <summary>Power it takes now to recharge.</summary>
        public int Recharging { get; private set; }
        public float Charge { get; private set; }
        public int Capacity => _spec.Capacity;
        public bool IsFinished => _blockObject.IsFinished;
        /// <summary>Works only while the grid gives less than half of the power.</summary>
        public bool EmergencyOnly { get; set; }
        /// <summary>Hours its charge keeps the building at full work without any grid power; 0 without a building.</summary>
        public float HoursWithoutPower => _nominal > 0 ? Charge / _nominal : 0f;

        /// <summary>Nobody needs to walk to it once it is built and stands at its building, so it needs no path.</summary>
        public bool IsUnconnectedBlocked => Host != null;
        public event EventHandler IsUnconnectedBlockedChanged;

        /// <summary>Text key of what it does now, for the windows.</summary>
        public string State
        {
            get
            {
                if (!_settings.Batteries || !BatteryPower.Ready) return "AttachedStorage.BatteryOff";
                if (Host == null) return "AttachedStorage.BatteryNoHost";
                if (Share > 0f && OwnDemand > 0) return "AttachedStorage.BatteryGiving";
                if (Recharging > 0) return "AttachedStorage.BatteryRecharging";
                if (Charge >= Capacity) return "AttachedStorage.BatteryFull";
                return Charge > 0f ? "AttachedStorage.BatteryWaiting" : "AttachedStorage.BatteryEmpty";
            }
        }

        public void Awake()
        {
            _spec = GetComponent<AttachedBatterySpec>();
            _blockObject = GetComponent<BlockObject>();
            Charge = _spec.StartCharge;
            _sinking = Part(_spec.SinkingPart);
            _rope = Part(_spec.RopePart);
            _pointer = Part(_spec.PointerPart);
            if (_sinking != null) _sinkingAt = _sinking.localPosition;
            if (_rope != null) _ropeAt = _rope.localScale;
            if (_pointer != null) _pointerAt = _pointer.localRotation;
            Show();
            DisableComponent();
        }

        public void OnEnterFinishedState()
        {
            Show();
            EnableComponent();
        }

        /// <summary>Finds its building as soon as a save is loaded, so it doesn't ask for a path while the game is still paused.</summary>
        public void PostLoadEntity()
        {
            if (_blockObject.IsFinished && BatteryPower.Ready && Host == null) Search();
        }

        public void OnExitFinishedState()
        {
            Leave();
            DisableComponent();
        }

        public void DeleteEntity() => Leave();

        public override void Tick()
        {
            if (!BatteryPower.Ready)
            {
                if (Host != null) Leave();
                return;
            }
            // Switched off it stays with its building, or it would ask for a path, but gives and takes nothing.
            var on = _settings.Batteries;
            if (Host != null && (!Host || !_hostBlock || !_hostBlock.IsFinished)) Leave();
            if (Host == null && !Search()) return;

            var hours = _dayNightCycle.FixedDeltaTimeInHours;
            OwnDemand = BatteryPower.OwnDemand(Host, _nominal);
            // The recharge of the last tick is part of the grid's demand now; the game drops it itself when the building changes.
            var before = Math.Max(0, Host.Actuals.PowerInput - OwnDemand);
            var graph = Host.Graph;
            Recharging = !on || graph == null || !Host.Active
                ? 0 : BatteryMath.Recharge(_spec.RechargePower, graph.PowerSurplus + before, Capacity - Charge, hours);
            if (Recharging != before) BatteryPower.SetDemand(Host, OwnDemand + Recharging);

            Share = on && Host.Active
                ? BatteryMath.Share(graph?.PowerEfficiency ?? 0f, EmergencyOnly, Charge, OwnDemand, hours) : 0f;
            Charge = Mathf.Clamp(Charge + Recharging * hours - BatteryMath.Used(Share, OwnDemand, hours), 0f, Capacity);
            Show();
        }

        private bool Search()
        {
            if (_ticksToSearch-- > 0) return false;
            _ticksToSearch = SearchEveryTicks;
            var host = AttachedStorageRules.PoweredHost(_blockService, _blockObject,
                other => other.IsFinished && BatteryPower.Of(other.GetComponent<MechanicalNode>()) == null);
            if (host == null) return false;
            var node = host.GetComponent<MechanicalNode>();
            if (!BatteryPower.TryClaim(node, this)) return false;
            Host = node;
            _hostBlock = host;
            _nominal = host.GetComponent<MechanicalNodeSpec>().PowerInput;
            IsUnconnectedBlockedChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void Leave()
        {
            Share = 0f;
            _ticksToSearch = 0;
            if (Host is null) return;
            BatteryPower.Release(Host, this);
            if (Recharging > 0 && Host && _hostBlock && _hostBlock.IsFinished)
                BatteryPower.SetDemand(Host, BatteryPower.OwnDemand(Host, _nominal));
            Recharging = 0;
            OwnDemand = 0;
            _nominal = 0;
            Host = null;
            _hostBlock = null;
            IsUnconnectedBlockedChanged?.Invoke(this, EventArgs.Empty);
        }

        private Transform Part(string name) => string.IsNullOrEmpty(name) ? null : GameObject.FindChildTransform(name);

        // How full it is: the weight hangs high or low on its rope, or the pointer turns.
        private void Show()
        {
            var used = 1f - Charge / Capacity;
            if (_sinking != null) _sinking.localPosition = _sinkingAt + Vector3.down * (used * _spec.SinkDistance);
            if (_rope != null) _rope.localScale = new Vector3(_ropeAt.x, _ropeAt.y * (1f + used * _spec.SinkDistance / _spec.RopeLength), _ropeAt.z);
            if (_pointer != null) _pointer.localRotation = _pointerAt * Quaternion.Euler(0f, 0f, used * _spec.PointerDegrees);
        }

        public void Save(IEntitySaver entitySaver)
        {
            var saver = entitySaver.GetComponent(SaveKey);
            saver.Set(ChargeKey, Charge);
            saver.Set(EmergencyKey, EmergencyOnly);
        }

        public void Load(IEntityLoader entityLoader)
        {
            if (!entityLoader.TryGetComponent(SaveKey, out var loader)) return;
            if (loader.Has(ChargeKey)) Charge = Mathf.Clamp(loader.Get(ChargeKey), 0f, Capacity);
            if (loader.Has(EmergencyKey)) EmergencyOnly = loader.Get(EmergencyKey);
            Show();
        }
    }
}
