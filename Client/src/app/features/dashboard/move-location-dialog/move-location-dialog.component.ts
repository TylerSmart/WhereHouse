import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { LocationNodeDto, MoveLocationNodeRequest } from '../../../core/models/location.models';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface MoveLocationDialogData {
  node: LocationNodeDto;
  availableTargets: LocationNodeDto[];
}

@Component({
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatFormFieldModule,
    MatButtonModule,
    MatIconModule,
    SearchableSelectComponent,
  ],
  selector: 'app-move-location-dialog',
  templateUrl: './move-location-dialog.component.html',
  styleUrl: './move-location-dialog.component.scss',
})
export class MoveLocationDialogComponent {
  protected readonly data = inject<MoveLocationDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef =
    inject<MatDialogRef<MoveLocationDialogComponent, MoveLocationNodeRequest>>(MatDialogRef);

  protected selectedParentId: string | null = this.data.node.parentId;

  protected readonly targetOptions: SearchableSelectOption<string>[] = [
    { value: '__ROOT__', label: 'Top-Level (Root Location)' },
    ...this.data.availableTargets.map((target) => ({
      value: target.id,
      label: `[${target.shortCode}] ${target.fullPath}`,
      sublabel: target.nodeType === 1 ? 'Movable Container' : 'Fixed Location',
    })),
  ];

  protected get selectedTargetValue(): string {
    return this.selectedParentId ?? '__ROOT__';
  }

  protected set selectedTargetValue(val: string | null) {
    this.selectedParentId = !val || val === '__ROOT__' ? null : val;
  }

  onConfirm(): void {
    this.dialogRef.close({ newParentId: this.selectedParentId });
  }
}
