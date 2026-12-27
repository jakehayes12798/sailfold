import type { ServiceIcon } from '@sailfold/shared/services';
import {
  AppWindow,
  BookOpen,
  ChefHat,
  Film,
  Folder,
  Gamepad2,
  House,
  Image,
  Inbox,
  Music,
  Search,
  type LucideIcon,
} from 'lucide-react';

export const iconFor: Record<ServiceIcon, LucideIcon> = {
  app: AppWindow,
  video: Film,
  requests: Inbox,
  books: BookOpen,
  search: Search,
  recipes: ChefHat,
  games: Gamepad2,
  photos: Image,
  music: Music,
  files: Folder,
  home: House,
};
