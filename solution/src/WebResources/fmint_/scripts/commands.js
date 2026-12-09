// Fetchmint Form Inbox: command bar actions for Submissions and Web forms.
// Plain browser JavaScript (no build step). Uses the documented Xrm client API only.
/* global Xrm */
var FormInbox = window.FormInbox || {};

(function (ns) {
  "use strict";

  var STATUS = { New: 614420001, Converted: 614420003, NeedsAttention: 614420004, Spam: 614420005, Failed: 614420006 };

  function id(formContext) {
    return formContext.data.entity.getId().replace(/[{}]/g, "").toLowerCase();
  }

  function execute(name, parameters, types, isFunction) {
    var request = { getMetadata: function () {
      var parameterTypes = {};
      Object.keys(types).forEach(function (key) { parameterTypes[key] = types[key]; });
      return { boundParameter: null, operationType: isFunction ? 1 : 0, operationName: name, parameterTypes: parameterTypes };
    } };
    Object.keys(parameters).forEach(function (key) { request[key] = parameters[key]; });
    return Xrm.WebApi.online.execute(request).then(function (response) { return response.json(); });
  }

  var GUID = { typeName: "Edm.Guid", structuralProperty: 1 };
  var BOOL = { typeName: "Edm.Boolean", structuralProperty: 1 };

  function alert(title, text) {
    return Xrm.Navigation.openAlertDialog({ title: title, text: text });
  }

  function fail(error) {
    Xrm.Utility.closeProgressIndicator();
    var message = (error && error.message) || String(error);
    // Lost the claim: someone (or the automatic conversion) is converting it right now.
    if (/RowVersion|0x80060882/.test(message)) message = "Someone else just converted or changed this submission. Refresh the page to see the result.";
    return alert("Form Inbox", message);
  }

  function status(formContext) {
    var attribute = formContext.getAttribute("fmint_status");
    return attribute ? attribute.getValue() : null;
  }

  // ---- Submission

  /** Convert with the rule chosen on the form, or the first matching rule. Runs with your own rights. */
  ns.convert = function (formContext) {
    var parameters = { SubmissionId: id(formContext), Manual: true };
    var types = { SubmissionId: GUID, Manual: BOOL };
    var rule = formContext.getAttribute("fmint_ruleid") && formContext.getAttribute("fmint_ruleid").getValue();
    if (rule && rule.length) {
      parameters.RuleId = rule[0].id.replace(/[{}]/g, "");
      types.RuleId = GUID;
    }
    var save = formContext.data.entity.getIsDirty() ? formContext.data.save() : Promise.resolve();
    Xrm.Utility.showProgressIndicator("Converting…");
    return save
      .then(function () { return execute("fmint_ConvertSubmission", parameters, types, false); })
      .then(function (result) {
        Xrm.Utility.closeProgressIndicator();
        return alert("Form Inbox", result.Outcome).then(function () { return formContext.data.refresh(false); });
      })
      .catch(fail);
  };

  ns.canConvert = function (formContext) {
    var s = status(formContext);
    return s === STATUS.New || s === STATUS.NeedsAttention || s === STATUS.Failed;
  };

  function setStatus(formContext, value) {
    formContext.getAttribute("fmint_status").setValue(value);
    return formContext.data.save().catch(fail);
  }

  /** Mark as spam: nothing is created; the submission is deleted after the spam retention period. */
  ns.markAsSpam = function (formContext) {
    return setStatus(formContext, STATUS.Spam);
  };

  ns.canMarkAsSpam = function (formContext) {
    var s = status(formContext);
    return s !== null && s !== STATUS.Converted && s !== STATUS.Spam;
  };

  /** Mark as spam from a view: selected submissions that aren't converted. */
  ns.markSelectedAsSpam = function (selectedIds, gridControl) {
    return Promise.all(selectedIds.map(function (selected) {
      return Xrm.WebApi.retrieveRecord("fmint_submission", selected, "?$select=fmint_status").then(function (row) {
        if (row.fmint_status === STATUS.Converted) return null;
        return Xrm.WebApi.updateRecord("fmint_submission", selected, { fmint_status: STATUS.Spam });
      });
    })).then(function () { gridControl.refresh(); }).catch(fail);
  };

  /** Process again: back to New, so the active rules run again (with the clicking user's rights). */
  ns.processAgain = function (formContext) {
    return setStatus(formContext, STATUS.New);
  };

  ns.canProcessAgain = function (formContext) {
    var s = status(formContext);
    return s === STATUS.NeedsAttention || s === STATUS.Failed || s === STATUS.Spam;
  };

  // ---- Web form

  /** Generate a new API key. Shown once; the old key stops working immediately. */
  ns.generateApiKey = function (formContext) {
    if (formContext.ui.getFormType() === 1) return alert("Form Inbox", "Save the web form first.");
    return Xrm.Navigation.openConfirmDialog({
      title: "Generate API key",
      text: "A new key replaces the current one immediately: systems that use the old key stop working. Continue?",
      confirmButtonLabel: "Generate",
    }).then(function (answer) {
      if (!answer.confirmed) return null;
      return execute("fmint_GenerateApiKey", { WebFormId: id(formContext) }, { WebFormId: GUID }, false)
        .then(function (result) {
          formContext.data.refresh(false);
          return alert("Your new API key (shown only once)",
            result.ApiKey + "\n\nCopy it now and store it in the sending system's secret settings. Send it in the X-Api-Key header.");
        });
    }).catch(fail);
  };

  function relayUrl() {
    var query = "?$select=defaultvalue&$filter=schemaname eq 'fmint_RelayUrl'&$expand=environmentvariabledefinition_environmentvariablevalue($select=value)";
    return Xrm.WebApi.retrieveMultipleRecords("environmentvariabledefinition", query).then(function (result) {
      var definition = result.entities[0];
      if (!definition) return null;
      var values = definition.environmentvariabledefinition_environmentvariablevalue || [];
      return (values.length && values[0].value) || definition.defaultvalue || null;
    });
  }

  function escapeHtml(text) {
    return String(text).replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }

  /** A plain HTML form that posts to the relay. No JavaScript needed on the website. */
  ns.sampleHtml = function (relay, formKey) {
    var action = (relay || "https://YOUR-RELAY.azurewebsites.net").replace(/\/+$/, "") + "/f/" + formKey;
    return [
      '<form action="' + escapeHtml(action) + '" method="post" enctype="multipart/form-data">',
      '  <label>Name <input name="name" autocomplete="name" required></label>',
      '  <label>Email <input type="email" name="email" autocomplete="email" required></label>',
      '  <label>Message <textarea name="message" rows="5"></textarea></label>',
      '  <label>Attachment <input type="file" name="attachment"></label>',
      '  <!-- Honeypot: people never fill this in. Add a Spam rule on "website is not empty". -->',
      '  <input type="text" name="website" tabindex="-1" autocomplete="off" aria-hidden="true" style="position:absolute;left:-10000px">',
      '  <button type="submit">Send</button>',
      "</form>",
    ].join("\n");
  };

  ns.copySampleHtml = function (formContext) {
    var key = formContext.getAttribute("fmint_formkey").getValue();
    if (!key) return alert("Form Inbox", "Enter or generate a form key first.");
    return relayUrl().then(function (relay) {
      var html = ns.sampleHtml(relay, key);
      var note = relay ? "" : "\n\nThe relay URL isn't set yet (environment variable Form Inbox relay URL); replace YOUR-RELAY.";
      var copy = navigator.clipboard && navigator.clipboard.writeText ? navigator.clipboard.writeText(html) : Promise.reject(new Error("no clipboard"));
      return copy.then(
        function () { return alert("Sample HTML copied", "Paste it into the website." + note); },
        function () { return alert("Sample HTML", html + note); });
    }).catch(fail);
  };

  /** New web forms get a random, URL-safe form key. */
  ns.onWebFormLoad = function (executionContext) {
    var formContext = executionContext.getFormContext();
    var key = formContext.getAttribute("fmint_formkey");
    if (formContext.ui.getFormType() === 1 && key && !key.getValue()) {
      var bytes = new Uint8Array(12);
      window.crypto.getRandomValues(bytes);
      var alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
      key.setValue(Array.prototype.map.call(bytes, function (b) { return alphabet[b % alphabet.length]; }).join("") +
        Array.prototype.map.call(bytes.slice(0, 4), function (b) { return alphabet[(b >> 2) % alphabet.length]; }).join(""));
    }
  };
})(FormInbox);
