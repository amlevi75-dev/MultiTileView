using System.Text.Json;

namespace TileView;

/// <summary>
/// Small scripts TileView runs inside pages. They only change how the page looks inside the tile;
/// they read nothing and send nothing anywhere. Results come back to TileView via ExecuteScriptAsync.
/// </summary>
internal static class PageScripts
{
    /// <summary>
    /// Shows only the element matching the selector, stretched over the whole tile; null restores the page.
    /// Everything else is hidden with CSS, so the real page (player, sign-in, token refresh) keeps working.
    /// Returns "ok", "off", "missing" (element not on the page yet) or "invalid" (bad selector).
    /// </summary>
    public static string Focus(string? selector) =>
        FocusTemplate.Replace("__SEL__", selector == null ? "null" : JsonSerializer.Serialize(selector));

    private const string FocusTemplate = """
(function(sel){
  var STYLE='tileview-focus-style', A='data-tileview-focus', ANC='data-tileview-anc';
  function clear(){
    var s=document.getElementById(STYLE); if(s) s.remove();
    document.querySelectorAll('['+A+'],['+ANC+']').forEach(function(e){e.removeAttribute(A);e.removeAttribute(ANC);});
  }
  if(!sel){ clear(); return 'off'; }
  var el; try { el=document.querySelector(sel); } catch(e) { return 'invalid'; }
  if(!el) return 'missing';
  if(el.hasAttribute(A) && document.getElementById(STYLE)) return 'ok';
  clear();
  el.setAttribute(A,'1');
  for(var p=el.parentElement;p;p=p.parentElement) p.setAttribute(ANC,'1');
  var s=document.createElement('style'); s.id=STYLE;
  s.textContent=
    'html,body{overflow:hidden!important}'+
    'body *{visibility:hidden!important}'+
    '['+A+'],['+A+'] *{visibility:visible!important}'+
    '['+ANC+']{transform:none!important;filter:none!important;perspective:none!important;contain:none!important;will-change:auto!important}'+
    '['+A+']{position:fixed!important;left:0!important;top:0!important;right:auto!important;bottom:auto!important;'+
      'width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;'+
      'min-width:0!important;min-height:0!important;margin:0!important;z-index:2147483646!important;'+
      'background:#000!important;transform:none!important;border:0!important;border-radius:0!important}'+
    'video['+A+'],iframe['+A+'],['+A+'] > video,['+A+'] > iframe{width:100%!important;height:100%!important;object-fit:contain!important}';
  (document.head||document.documentElement).appendChild(s);
  return 'ok';
})(__SEL__)
""";

    /// <summary>
    /// Starts the interactive picker: a transparent layer highlights the element under the mouse
    /// (works over iframes too). Click = choose, ↑/↓ = larger/smaller element, Esc = cancel.
    /// The chosen CSS selector is left in window.__tvPicked for TileView to read.
    /// </summary>
    public const string StartPicker = """
(function(){
  if(window.__tvPickActive) return 'busy';
  window.__tvPickActive=true; window.__tvPicked=null;
  var Z=2147483647, cur=null, stack=[];
  var shield=document.createElement('div'), box=document.createElement('div'), tip=document.createElement('div');
  shield.style.cssText='position:fixed;left:0;top:0;width:100vw;height:100vh;z-index:'+Z+';cursor:crosshair;background:transparent';
  box.style.cssText='position:fixed;pointer-events:none;z-index:'+Z+';border:3px solid #ff2d55;background:rgba(255,45,85,.18);box-sizing:border-box;display:none';
  tip.style.cssText='position:fixed;left:8px;top:8px;pointer-events:none;z-index:'+Z+';background:#ff2d55;color:#fff;font:bold 14px Segoe UI,Arial,sans-serif;padding:6px 10px;border-radius:4px;direction:ltr';
  tip.textContent='Click the part to show   •   ↑ bigger   ↓ smaller   •   Esc cancel';
  var root=document.documentElement;
  root.appendChild(shield); root.appendChild(box); root.appendChild(tip);

  function under(x,y){
    var list=document.elementsFromPoint(x,y);
    for(var i=0;i<list.length;i++){ var e=list[i]; if(e!==shield&&e!==box&&e!==tip&&e!==root&&e!==document.body) return e; }
    return null;
  }
  function show(el){
    cur=el;
    if(!el){ box.style.display='none'; return; }
    var r=el.getBoundingClientRect();
    box.style.display='block'; box.style.left=r.left+'px'; box.style.top=r.top+'px';
    box.style.width=r.width+'px'; box.style.height=r.height+'px';
  }
  function path(el){
    var parts=[];
    while(el && el.nodeType===1 && el!==root){
      if(el.id){
        var idSel='#'+CSS.escape(el.id);
        try { if(document.querySelectorAll(idSel).length===1){ parts.unshift(idSel); break; } } catch(e) {}
      }
      var tag=el.tagName.toLowerCase(), i=1, n=0, s=el;
      while((s=s.previousElementSibling)) if(s.tagName===el.tagName) i++;
      if(el.parentElement) for(var c=el.parentElement.firstElementChild;c;c=c.nextElementSibling) if(c.tagName===el.tagName) n++;
      parts.unshift(n>1 ? tag+':nth-of-type('+i+')' : tag);
      el=el.parentElement;
    }
    return parts.join(' > ');
  }
  function done(v){
    window.__tvPicked=v; window.__tvPickActive=false;
    shield.remove(); box.remove(); tip.remove();
    document.removeEventListener('keydown',kd,true);
  }
  function kd(e){
    if(e.key==='Escape'){ e.preventDefault(); done(''); }
    else if(e.key==='ArrowUp' && cur && cur.parentElement && cur.parentElement!==root && cur.parentElement!==document.body){ e.preventDefault(); stack.push(cur); show(cur.parentElement); }
    else if(e.key==='ArrowDown' && stack.length){ e.preventDefault(); show(stack.pop()); }
  }
  shield.addEventListener('mousemove',function(e){ stack=[]; show(under(e.clientX,e.clientY)); });
  shield.addEventListener('click',function(e){ e.preventDefault(); e.stopPropagation(); if(cur) done(path(cur)); });
  shield.addEventListener('contextmenu',function(e){ e.preventDefault(); done(''); });
  document.addEventListener('keydown',kd,true);
  window.__tvPickCancel=function(){ if(window.__tvPickActive) done(''); };
  return 'started';
})()
""";

    /// <summary>
    /// Read-only: returns [currentTime, area] of the largest video in this frame, or null when there is none.
    /// Used by the freeze watchdog. Reads no page data and sends nothing.
    /// </summary>
    public const string VideoProgress = """
(function(){
  var best=null, area=0;
  document.querySelectorAll('video').forEach(function(v){
    var a=v.clientWidth*v.clientHeight;
    if(a>area){ area=a; best=v; }
  });
  return best ? [best.currentTime, area] : null;
})()
""";

    public const string ReadPicked = "window.__tvPicked === undefined ? null : window.__tvPicked";
    public const string CancelPicker = "window.__tvPickCancel && window.__tvPickCancel()";
}
