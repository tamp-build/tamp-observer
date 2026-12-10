namespace Tamp.Observer.Browser.Tests;

/// <summary>
/// One marker string the fixture page (Fixture/masking.html, Fixture/fixture.js) places somewhere a recording could pick
/// it up, and what the masking levels promise about it.
/// </summary>
/// <param name="Needle">The exact text searched for in the stored replay.</param>
/// <param name="Where">Where the page puts it, to name the leaking element when one leaks.</param>
/// <param name="VisibleAtDefault">Whether the default level may record it, per the documented limitation. Strict may
/// record none.</param>
/// <param name="Rule">The documented rule that decides <paramref name="VisibleAtDefault"/>.</param>
public sealed record Marker(string Needle, string Where, bool VisibleAtDefault, string Rule);

/// <summary>
/// Every marker on the fixture page. The default-level expectations come from the masking table in
/// src/Tamp.Observer.Connector.Blazor/README.md ("Privacy and masking levels") and the level comments in
/// frontend/src/lib/replay/masking.ts: default masks inputs, scrubs page text and the text attributes (title, alt,
/// placeholder, ARIA labels) of pattern-matched PII (emails, long numbers, tokens, JWTs, secret-shaped key=value
/// pairs), masks HTML comments outright, records every other attribute, images and CSS (its URLs and strings) as they
/// are, keeps page and network paths, never records a query string or fragment of the page or network URLs, and never
/// records canvas. Strict records none of them.
/// </summary>
public static class Markers
{
    private const string Names = "default: names are not a PII pattern";
    private const string Email = "default: emails are scrubbed";
    private const string Input = "every level: inputs are masked";
    private const string Recorded = "default: attributes other than text attributes are recorded as they are";
    private const string Query = "every level: page and network query strings and fragments are never recorded";
    private const string Comment = "default and strict: HTML comments are masked";
    private const string Css = "default: CSS is recorded as the page wrote it, strings included";

    public static readonly Marker[] All =
    [
        // Page text, present in the first snapshot.
        new("QxzTextName", "text node of p#text-name", true, Names),
        new("qxz.textemail", "text node of p#text-email (an email)", false, Email),
        new("4929 3812 7765 0143", "text node of p#text-card (a card number)", false, "default: long numbers are scrubbed"),
        new("QxzCommentName", "HTML comment in body", false, Comment),
        new("QxzMaskClass", "text of p#mask-class (class tamp-mask)", false, "every level: tamp-mask masks the element's text"),
        new("QxzBlockClass", "text inside div#block-class (class tamp-block)", false, "every level: tamp-block replaces the element"),

        // Attributes.
        new("QxzTitleName", "title of span#attr-title-name", true, Names),
        new("qxz.titleemail", "title of span#attr-title-email (an email)", false, Email),
        new("QxzAriaName", "aria-label of button#attr-aria", true, Names),
        new("qxz.placeholder", "placeholder of input#input-placeholder (an email)", false, Email),
        new("QxzDataAttr", "data-customer of div#attr-data", true, Recorded),
        new("qxz.dataemail", "data-contact of div#attr-data (an email in a non-text attribute)", true, Recorded),
        new("qxzlinkpath", "href path of a#link", true, Recorded),

        // Inputs.
        new("QxzInputPreset", "value attribute of input#input-preset", false, Input),
        new("QxzPasswordPreset", "value of input#input-password (type password)", false, Input),
        new("QxzTextareaPreset", "content of textarea#textarea-preset", false, Input),
        new("QxzTypedValue", "typed into input#input-typed with real key events", false, Input),
        new("QxzScriptedValue", "value set by script on input#input-scripted, with an input event", false, Input),

        // Images, canvas and CSS.
        new("qxzimgpath", "src path of img#image", true, "default: images are recorded"),
        new("QxzImgQueryValue", "src query of img#image", true,
            Recorded + " (the never-recorded query rule covers page, network and error URLs, not attributes)"),
        new("QxzImgAlt", "alt of img#image", true, Names),
        new("QxzCanvasText", "text drawn on canvas#canvas", false, "every level: canvas recording is off"),
        new("qxzcssurl", "background-image url() in the style of div#css-url", true, "default: URLs in CSS are recorded"),
        new("QxzStyleContent", "content string of #css-content::before in the page's <style>", true, Css),
        new("QxzInlineContent", "content string in the style attribute of p#css-content", true, Css),

        // Shadow DOM (open), present in the first snapshot.
        new("QxzShadowName", "text of p#shadow-name in the shadow root of div#shadow-host", true, Names),
        new("QxzShadowRootText", "text placed directly in the shadow root of div#shadow-host", true, Names),
        new("qxz.shadowemail", "text of p#shadow-email in the shadow root (an email)", false, Email),
        new("QxzShadowInput", "value of input#shadow-input in the shadow root", false, Input),
        new("QxzShadowTitle", "title of span#shadow-title in the shadow root", true, Names),

        // The page URL.
        new("QxzPageQueryValue", "the page URL's query string", false, Query),
        new("qxzpagefragment", "the page URL's fragment", false, Query),

        // Changes after the first snapshot (fixture.mutate), through rrweb's incremental events.
        new("QxzDynamicName", "text of a p added to div#dynamic", true, Names),
        new("qxz.dynemail", "text of a p added to div#dynamic (an email)", false, Email),
        new("QxzChangedText", "text node of p#text-change, changed", true, Names),
        new("qxz.dyntitle", "title of span#attr-title-name, changed to an email", false, Email),
        new("QxzDynData", "data-state of span#attr-title-name, added", true, Recorded),
        new("QxzDynShadowRoot", "text added directly to the shadow root", true, Names),
        new("qxz.dynshadow", "text added directly to the shadow root (an email)", false, Email),
        new("qxzdynimg", "src path of an img added to div#dynamic", true, "default: images are recorded"),
        new("QxzConsoleName", "console.log message", true, "default: console breadcrumbs are scrubbed of PII patterns only"),
        new("qxz.consolemail", "console.log message (an email)", false, Email),
        new("qxznetpath", "path of a fetch() the page made (network row)", true, "default: network paths are recorded"),
        new("QxzNetQueryValue", "query of a fetch() the page made (network row)", false, Query),
        new("QxzRuleContent", "content string of a rule added with CSSStyleSheet.insertRule", true, Css),
        new("QxzRuleSetContent", "quotes string set with setProperty on that inserted rule", true, Css),
        new("QxzDynInlineContent", "custom property string set on p#css-content's inline style", true, Css),
        new("QxzDynComment", "HTML comment added to div#dynamic", false, Comment),
        new("QxzChangedComment", "that added comment's text, changed", false, Comment),
        new("QxzRootComment", "text of a comment directly under the document (outside <html>), changed", false, Comment),
    ];

    /// <summary>What the page types into input#input-typed.</summary>
    public const string Typed = "QxzTypedValue";

    /// <summary>The id of an element the fixture adds at the end of its changes, which the player must show after seeking
    /// to the end; every level records ids.</summary>
    public const string DoneSentinel = "fixture-done";

    /// <summary>The id of the element the fixture adds last: once it is stored, the whole recording is.</summary>
    public const string EndSentinel = "fixture-end";
}
