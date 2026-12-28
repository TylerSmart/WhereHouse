import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  BarcodeProductLookupDto,
  CsvImportRequest,
  ImportResultDto,
  JsonImportRequest,
  PortabilityEntityType,
  RapidBatchIntakeRequest,
  RapidBatchIntakeResponseDto,
  RapidIntakeItemRequest,
  VisionScanResponseDto,
  VisionStatusDto,
  WhereHouseExportBundleDto,
} from '../../models/intake-portability.models';
import { ItemDto } from '../../models/item.models';

@Service()
export class IntakePortabilityService {
  private readonly http = inject(HttpClient);

  lookupBarcode(barcode: string): Observable<BarcodeProductLookupDto> {
    return this.http.get<BarcodeProductLookupDto>(
      apiUrl(`/intake/barcode/${encodeURIComponent(barcode.trim())}`),
    );
  }

  createRapidItem(request: RapidIntakeItemRequest): Observable<ItemDto> {
    return this.http.post<ItemDto>(apiUrl('/intake/rapid'), request);
  }

  createRapidBatch(request: RapidBatchIntakeRequest): Observable<RapidBatchIntakeResponseDto> {
    return this.http.post<RapidBatchIntakeResponseDto>(apiUrl('/intake/rapid-batch'), request);
  }

  getVisionStatus(): Observable<VisionStatusDto> {
    return this.http.get<VisionStatusDto>(apiUrl('/intake/vision/status'));
  }

  scanBinPhoto(file: File): Observable<VisionScanResponseDto> {
    const formData = new FormData();
    formData.append('file', file);
    return this.http.post<VisionScanResponseDto>(apiUrl('/intake/vision/bin-scan'), formData);
  }

  scanReceiptPhoto(file: File, nameplate = false): Observable<VisionScanResponseDto> {
    const formData = new FormData();
    formData.append('file', file);
    const params = new HttpParams().set('nameplate', String(nameplate));
    return this.http.post<VisionScanResponseDto>(apiUrl('/intake/vision/receipt-scan'), formData, {
      params,
    });
  }

  exportJsonBundle(): Observable<WhereHouseExportBundleDto> {
    return this.http.get<WhereHouseExportBundleDto>(apiUrl('/portability/export/json'));
  }

  exportFullBackupZip(): Observable<Blob> {
    return this.http.get(apiUrl('/portability/export/zip'), {
      responseType: 'blob',
    });
  }

  exportCsv(entityType: PortabilityEntityType): Observable<string> {
    const params = new HttpParams().set('entityType', entityType.toString());
    return this.http.get(apiUrl('/portability/export/csv'), {
      params,
      responseType: 'text',
    });
  }

  importJsonBundle(request: JsonImportRequest): Observable<ImportResultDto> {
    return this.http.post<ImportResultDto>(apiUrl('/portability/import/json'), request);
  }

  importCsv(request: CsvImportRequest): Observable<ImportResultDto> {
    return this.http.post<ImportResultDto>(apiUrl('/portability/import/csv'), request);
  }

  importFullBackupZip(
    file: File,
    dryRun = true,
    updateExisting = true,
  ): Observable<ImportResultDto> {
    const formData = new FormData();
    formData.append('file', file);
    formData.append('dryRun', String(dryRun));
    formData.append('updateExisting', String(updateExisting));
    return this.http.post<ImportResultDto>(apiUrl('/portability/import/zip'), formData);
  }
}
