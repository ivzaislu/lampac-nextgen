using Microsoft.AspNetCore.Mvc;

namespace __NAMESPACE__;

[Route("__ROUTE__")]
public class __NAMESPACE__Controller : Controller
{
    [HttpGet("ping")]
    public string Ping() => "__MODULE__ module is loaded";
}