import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { Api, errorMessage } from './api';

type Product = { id: string; title: string; quantity: number | null };
type AlertData = {
  lowStock: { id: string; title: string; quantity: number | null }[];
  overdueApprovals: { id: string; title: string }[];
};
type Forecast = {
  available: boolean;
  reason?: string;
  predictedDailyConsumption?: number[];
  method?: string;
  trainingDays?: number;
};
type ExpenseAnomalies = {
  available: boolean;
  reason?: string;
  method?: string;
  items?: { id: string; title: string; amount: number }[];
};

@Component({
  selector: 'app-analytics-page',
  imports: [FormsModule, MatButtonModule],
  templateUrl: './analytics-page.html',
})
export class AnalyticsPage {
  readonly canMove = ['admin', 'manager'].includes(sessionStorage.getItem('ops-role') ?? '');
  readonly products = signal<Product[]>([]);
  readonly alerts = signal<AlertData | null>(null);
  readonly anomalies = signal<ExpenseAnomalies | null>(null);
  readonly forecast = signal<Forecast | null>(null);
  readonly error = signal('');
  readonly notice = signal('');
  productId = '';
  delta = -1;
  reason = 'consumption';
  barHeight(value: number, values: number[]): number {
    return Math.max(0, (value / Math.max(1, ...values)) * 112);
  }
  constructor(private readonly api: Api) {
    this.load();
  }
  load(): void {
    this.api.get<{ items: Product[] }>('/records/product?pageSize=100').subscribe({
      next: (x) => {
        this.products.set(x.items);
        if (!this.productId && x.items.length) this.productId = x.items[0].id;
      },
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api.get<AlertData>('/analytics/alerts').subscribe({
      next: (x) => this.alerts.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
    this.api.get<ExpenseAnomalies>('/analytics/expenses/anomalies').subscribe({
      next: (x) => this.anomalies.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  move(): void {
    if (!this.productId) return;
    this.api
      .post(`/inventory/${this.productId}/movements`, { delta: this.delta, reason: this.reason })
      .subscribe({
        next: () => {
          this.notice.set('Inventory movement saved.');
          this.load();
        },
        error: (e) => this.error.set(errorMessage(e)),
      });
  }
  predict(): void {
    if (!this.productId) return;
    this.api.get<Forecast>(`/analytics/inventory/${this.productId}/forecast`).subscribe({
      next: (x) => this.forecast.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
}
