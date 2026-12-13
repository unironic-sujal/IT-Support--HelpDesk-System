import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CategoryInfo, SubCategory, SubCategoryFilterOption } from './requests.models';

@Injectable({ providedIn: 'root' })
export class CatalogService {
  private readonly http = inject(HttpClient);

  getSubCategories(): Observable<SubCategory[]> {
    return this.http.get<SubCategory[]>(`${environment.apiBaseUrl}/api/subcategories`);
  }

  /** Every sub-category, deactivated ones too, so requests that use them stay filterable. */
  getSubCategoryFilterOptions(): Observable<SubCategoryFilterOption[]> {
    return this.http.get<SubCategoryFilterOption[]>(`${environment.apiBaseUrl}/api/subcategories/filter-options`);
  }

  /** The category name and description Requesters see (US-3.3 AC1). */
  getCategory(): Observable<CategoryInfo> {
    return this.http.get<CategoryInfo>(`${environment.apiBaseUrl}/api/category`);
  }
}