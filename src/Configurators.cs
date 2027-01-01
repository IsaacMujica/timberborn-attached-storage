using Bindito.Core;
using Timberborn.Rendering;
using Timberborn.BlockSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Stockpiles;
using Timberborn.TemplateInstantiation;

namespace TimberbornAttachedStorage
{
    [Context("Game")]
    public sealed class AttachedStorageGameConfigurator : Configurator
    {
        protected override void Configure()
        {
            Bind<AttachedStorageRegistry>().AsSingleton();
            Bind<AttachedStorage>().AsTransient();
            Bind<AttachedStorageFragment>().AsSingleton();
            Bind<AttachedSupplySettings>().AsSingleton();
            Bind<AttachedSupplySettingsWindow>().AsSingleton();
            Bind<AttachedSupply>().AsTransient();
            Bind<AttachedSupplyNeighbourhood>().AsSingleton();
            Bind<AttachedSupplyFragment>().AsSingleton();
            Bind<AttachedBattery>().AsTransient();
            Bind<AttachedGoodsLook>().AsTransient();
            Bind<AttachedBatteryFragment>().AsSingleton();
            MultiBind<IBlockObjectValidator>().To<AttachedStorageValidator>().AsSingleton();
            MultiBind<TemplateModule>().ToProvider<TemplateModuleProvider>().AsSingleton();
            MultiBind<EntityPanelModule>().ToProvider<PanelModuleProvider>().AsSingleton();
        }

        private sealed class TemplateModuleProvider : IProvider<TemplateModule>
        {
            public TemplateModule Get()
            {
                var builder = new TemplateModule.Builder();
                builder.AddDecorator<Stockpile, AttachedStorage>();
                builder.AddDecorator<Stockpile, AttachedSupply>();
                builder.AddDecorator<AttachedBatterySpec, AttachedBattery>();
                builder.AddDecorator<AttachedGoodsLookSpec, AttachedGoodsLook>();
            // The game adds it only to storage it draws goods in itself.
            builder.AddDecorator<AttachedGoodsLookSpec, EntityMaterials>();
                return builder.Build();
            }
        }

        private sealed class PanelModuleProvider : IProvider<EntityPanelModule>
        {
            private readonly AttachedStorageFragment _fragment;
            private readonly AttachedSupplyFragment _supplyFragment;
            private readonly AttachedBatteryFragment _batteryFragment;

            public PanelModuleProvider(AttachedStorageFragment fragment, AttachedSupplyFragment supplyFragment,
                AttachedBatteryFragment batteryFragment)
            {
                _batteryFragment = batteryFragment;
                _fragment = fragment;
                _supplyFragment = supplyFragment;
            }

            public EntityPanelModule Get()
            {
                var builder = new EntityPanelModule.Builder();
                builder.AddMiddleFragment(_fragment);
                builder.AddMiddleFragment(_supplyFragment);
                builder.AddMiddleFragment(_batteryFragment);
                return builder.Build();
            }
        }
    }
}
