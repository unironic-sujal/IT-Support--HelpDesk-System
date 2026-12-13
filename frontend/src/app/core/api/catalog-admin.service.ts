import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdminSubCategory,
  CatalogAuditEntry,
  CategoryRecord,
  DeleteSubCategoryResult,
  SaveSubCategoryPayload,
  UpdateCategoryPayload,
} from './catalog-admin.models';

@Injectable({ providedIn: 'root' })
export class CatalogAdminService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/admin/catalog`;

  category(): Observable<CategoryRecord> {
    return this.http.get<CategoryRecord>(`${this.url}/category`);
  }

  updateCategory(payload: UpdateCategoryPayload): Observable<CategoryRecord> {
    return this.http.put<CategoryRecord>(`${this.url}/category`, payload);
  }

  subCategories(): Observable<AdminSubCategory[]> {
    return this.http.get<AdminSubCategory[]>(`${this.url}/sub-categories`);
  }

  create(payload: SaveSubCategoryPayload): Observable<AdminSubCategory> {
    return this.http.post<AdminSubCategory>(`${this.url}/sub-categories`, payload);
  }

  update(id: number, payload: SaveSubCategoryPayload): Observable<AdminSubCategory> {
    return this.http.put<AdminSubCategory>(`${this.url}/sub-categories/${id}`, payload);
  }

  remove(id: number): Observable<DeleteSubCategoryResult> {
    return this.http.delete<DeleteSubCategoryResult>(`${this.url}/sub-categories/${id}`);
  }

  audit(): Observable<CatalogAuditEntry[]> {
    return this.http.get<CatalogAuditEntry[]>(`${this.url}/audit`);
  }
}
