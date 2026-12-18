using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;
using Shared;
using Shared.Attributes;
using Shared.Models.Base;
using Shared.Models.Templates;
using Shared.Services;
using Shared.Services.RxEnumerate;
using Shared.Services.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;

namespace __NAMESPACE__;

public class __NAMESPACE__Controller : BaseOnlineController
{
    public __NAMESPACE__Controller() : base(ModInit.conf)
    {
    }

    [HttpGet, Staticache(manually: true)]
    [Route("lite/__ROUTE__")]
    async public Task<ActionResult> Index(long kinopoisk_id, string title, string original_title, short serial, short s = -1)
    {
        if (string.IsNullOrWhiteSpace(title))
            return OnError();

        if (await IsRequestBlocked(rch: true))
            return badInitMsg;

        // TODO: implement the source integration here:
        // - fetch and parse the source with httpHydra (see InvokeCacheResult usage
        //   in Modules/OnlineRUS providers for the caching pattern)
        // - build the Lampa template (Movie / Serial) and return it
        return OnError();
    }
}