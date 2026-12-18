using Shared.Models.Events;
using Shared.Models.Module;
using Shared.Models.Module.Interfaces;

namespace __NAMESPACE__;

// Utility module skeleton (hook points without an online source),
// distilled from Modules/LogUserRequest-Lite and the Quality module.
public class ModInit : IModuleLoaded
{
    public void Loaded(InitspaceModel baseconf)
    {
        // subscribe to events here if needed, e.g.:
        // EventListener.UpdateInitFile += UpdateConf;
        // EventListener.AppReplace += AppReplace;
    }

    public void Dispose()
    {
        // unsubscribe events here, e.g.:
        // EventListener.UpdateInitFile -= UpdateConf;
    }
}