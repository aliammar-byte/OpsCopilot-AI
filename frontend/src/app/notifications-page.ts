import { Component, OnDestroy, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { HubConnection, HubConnectionBuilder } from '@microsoft/signalr';
import { Api, errorMessage } from './api';

type NotificationItem = {
  id: string;
  title: string;
  body: string;
  read: boolean;
  createdAt: string;
};

@Component({
  selector: 'app-notifications-page',
  imports: [MatButtonModule],
  templateUrl: './notifications-page.html',
})
export class NotificationsPage implements OnDestroy {
  readonly notifications = signal<NotificationItem[]>([]);
  readonly error = signal('');
  readonly notice = signal('');
  readonly reading = signal<string | null>(null);
  private readonly connection: HubConnection;
  private reconnectTimer?: ReturnType<typeof setTimeout>;
  private destroyed = false;
  constructor(private readonly api: Api) {
    this.load();
    this.connection = new HubConnectionBuilder()
      .withUrl('/hubs/notifications', {
        accessTokenFactory: () => sessionStorage.getItem('ops-token') ?? '',
      })
      .withAutomaticReconnect()
      .build();
    this.connection.on('notification', () => this.load());
    this.connection.onreconnected(() => this.load());
    this.connection.onclose(() => this.scheduleReconnect());
    void this.connect();
  }
  private async connect(): Promise<void> {
    if (this.destroyed) return;
    try {
      await this.connection.start();
      this.error.set('');
      this.load();
    } catch {
      this.error.set('Live updates are reconnecting. Notifications can still be refreshed.');
      this.scheduleReconnect();
    }
  }
  private scheduleReconnect(): void {
    if (this.destroyed || this.reconnectTimer) return;
    this.reconnectTimer = setTimeout(() => {
      this.reconnectTimer = undefined;
      void this.connect();
    }, 10_000);
  }
  load(): void {
    this.api.get<NotificationItem[]>('/notifications').subscribe({
      next: (x) => this.notifications.set(x),
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
  markRead(id: string): void {
    if (this.reading()) return;
    this.reading.set(id);
    this.error.set('');
    this.api.post(`/notifications/${id}/read`, {}).subscribe({
      next: () => {
        this.reading.set(null);
        this.notice.set('Notification marked read.');
        this.load();
      },
      error: (e) => {
        this.reading.set(null);
        this.error.set(errorMessage(e));
      },
    });
  }
  ngOnDestroy(): void {
    this.destroyed = true;
    if (this.reconnectTimer) clearTimeout(this.reconnectTimer);
    void this.connection.stop();
  }
}
