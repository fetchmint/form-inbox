import * as React from "react";
import { IInputs, IOutputs } from "./generated/ManifestTypes";
import { createDataverseApi, isHarnessPlaceholder, getRecordId } from "../shared/dataverse";
import { FAKE_WEB_FORM_ID } from "../shared/fakeApi";
import { normalizeGuid } from "../shared/odata";
import { Services, Shell, createStrings } from "../shared/ui";
import { RuleDesigner as RuleDesignerView } from "./RuleDesigner";

/** Visual editor for a Rule's fmint_definition. Also bound to fmint_webformid to know the form's fields. */
export class RuleDesigner implements ComponentFramework.ReactControl<IInputs, IOutputs> {
    private services: Services;
    private notifyOutputChanged: () => void;
    private output: string | undefined;

    public init(context: ComponentFramework.Context<IInputs>, notifyOutputChanged: () => void): void {
        this.notifyOutputChanged = notifyOutputChanged;
        this.services = { t: createStrings(context.resources, "RuleDesigner"), api: createDataverseApi(context) };
    }

    public updateView(context: ComponentFramework.Context<IInputs>): React.ReactElement {
        const api = this.services.api;
        const raw = context.parameters.definition.raw;
        let webFormId = normalizeGuid(context.parameters.webForm?.raw?.[0]?.id);
        // The local test harness has no web form; use the fake one.
        if (!webFormId && api.isFake) webFormId = FAKE_WEB_FORM_ID;
        return React.createElement(
            Shell,
            { services: this.services },
            React.createElement(RuleDesignerView, {
                value: isHarnessPlaceholder(api, raw) ? null : raw,
                webFormId,
                ruleId: getRecordId(context),
                disabled: context.mode.isControlDisabled,
                onChange: this.onChange,
            }),
        );
    }

    private onChange = (json: string): void => {
        this.output = json;
        this.notifyOutputChanged();
    };

    /** Only the definition is written; the web form lookup is read-only for this control. */
    public getOutputs(): IOutputs {
        return { definition: this.output };
    }

    public destroy(): void {
        // Nothing to clean up.
    }
}
