import * as React from "react";
import { IInputs, IOutputs } from "./generated/ManifestTypes";
import { createDataverseApi, isDesigner, isHarnessPlaceholder } from "../shared/dataverse";
import { Services, Shell, createStrings } from "../shared/ui";
import { SetupPage as SetupPageView } from "./SetupPage";

/** Read-only Setup page. Hosted full-screen, so it fills whatever space it gets. */
export class SetupPage implements ComponentFramework.ReactControl<IInputs, IOutputs> {
    private services: Services;
    private designer = false;

    public init(context: ComponentFramework.Context<IInputs>): void {
        context.mode.trackContainerResize(true);
        this.services = { t: createStrings(context.resources, "SetupPage"), api: createDataverseApi(context) };
        this.designer = isDesigner(context);
    }

    public updateView(context: ComponentFramework.Context<IInputs>): React.ReactElement {
        const title = context.parameters.title?.raw ?? null;
        const height = context.mode.allocatedHeight > 0 ? `${context.mode.allocatedHeight}px` : "100%";
        return React.createElement(
            Shell,
            { services: this.services, style: { height } },
            React.createElement(SetupPageView, { title: isHarnessPlaceholder(this.services.api, title) ? null : title, designer: this.designer }),
        );
    }

    public getOutputs(): IOutputs {
        return {};
    }

    public destroy(): void {
        // Nothing to clean up.
    }
}
