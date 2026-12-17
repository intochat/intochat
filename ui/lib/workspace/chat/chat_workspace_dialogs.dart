import 'package:flutter/material.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../friends/friends_client.dart';
import 'spaces_client.dart';

/// Shared modal dialogs for [ChatWorkspaceWindow].
class ChatWorkspaceDialogCard extends StatelessWidget {
  const ChatWorkspaceDialogCard({
    super.key,
    required this.title,
    required this.submitLabel,
    this.submitKey,
    required this.onSubmit,
    required this.children,
  });

  final String title, submitLabel;
  final Key? submitKey;
  final VoidCallback onSubmit;
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Dialog(
      backgroundColor: UiColors.transparent,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 460),
        child: Container(
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
            boxShadow: UiShadows.lg(c),
          ),
          padding: EdgeInsets.all(tokens.p20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(title, style: UiType.displayStyle(20, color: c.textStrong)),
              SizedBox(height: tokens.p14),
              ...children,
              SizedBox(height: tokens.p16),
              Row(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  UiMixButton.preset(
                    label: 'Cancel',
                    style: UiMixButtonStyle.secondary,
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                  SizedBox(width: tokens.p8),
                  UiMixButton.preset(
                    key: submitKey,
                    label: submitLabel,
                    style: UiMixButtonStyle.primary,
                    onPressed: onSubmit,
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class CreateRoomDialog extends StatefulWidget {
  const CreateRoomDialog({super.key, this.friends = const []});
  final List<FriendEntryDto> friends;

  @override
  State<CreateRoomDialog> createState() => _CreateRoomDialogState();
}

class _CreateRoomDialogState extends State<CreateRoomDialog> {
  final _titleCtrl = TextEditingController();
  final Set<String> _selectedAccounts = {};
  bool _includeIno = true;

  @override
  void dispose() {
    _titleCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return ChatWorkspaceDialogCard(
      title: 'New encrypted room',
      submitLabel: 'Create room',
      submitKey: const ValueKey('create-room-submit-btn'),
      onSubmit: () {
        final title = _titleCtrl.text.trim();
        if (title.isEmpty) return;
        Navigator.of(context).pop((
          title: title,
          includeIno: _includeIno,
          memberAccounts: _selectedAccounts.toList(growable: false),
        ));
      },
      children: [
        UiMixField(
          key: const ValueKey('create-room-title-field'),
          label: 'Room name',
          controller: _titleCtrl,
          placeholder: 'Design sprint',
          autofocus: true,
        ),
        if (widget.friends.isNotEmpty) ...[
          SizedBox(height: tokens.p12),
          ConstrainedBox(
            constraints: const BoxConstraints(maxHeight: 150),
            child: ListView(
              shrinkWrap: true,
              children: [
                for (final f in widget.friends)
                  CheckboxListTile(
                    key: ValueKey('create-room-friend:${f.account}'),
                    dense: true,
                    contentPadding: EdgeInsets.zero,
                    value: _selectedAccounts.contains(f.account),
                    title: Text(
                      f.displayName,
                      style: UiType.textStyle(13.5, color: c.textStrong),
                    ),
                    onChanged: (v) => setState(() {
                      if (v == true) {
                        _selectedAccounts.add(f.account);
                      } else {
                        _selectedAccounts.remove(f.account);
                      }
                    }),
                  ),
              ],
            ),
          ),
        ],
        SizedBox(height: tokens.p10),
        Row(
          children: [
            Checkbox(
              value: _includeIno,
              onChanged: (v) => setState(() => _includeIno = v ?? true),
            ),
            Text(
              'Include @Ino in this room',
              style: UiType.textStyle(13.5, color: c.textBody),
            ),
          ],
        ),
      ],
    );
  }
}

class RenameThreadDialog extends StatefulWidget {
  const RenameThreadDialog({super.key, required this.initialTitle});
  final String initialTitle;
  @override
  State<RenameThreadDialog> createState() => _RenameThreadDialogState();
}

class _RenameThreadDialogState extends State<RenameThreadDialog> {
  late final _ctrl = TextEditingController(text: widget.initialTitle);
  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => ChatWorkspaceDialogCard(
    title: 'Rename chat',
    submitLabel: 'Save',
    submitKey: const ValueKey('rename-chat-submit-btn'),
    onSubmit: () => Navigator.of(context).pop(_ctrl.text.trim()),
    children: [
      UiMixField(
        key: const ValueKey('rename-chat-field'),
        label: 'Chat title',
        controller: _ctrl,
        autofocus: true,
      ),
    ],
  );
}

class CreateSpaceChannelDialog extends StatefulWidget {
  const CreateSpaceChannelDialog({super.key, this.categoryId});
  final String? categoryId;

  @override
  State<CreateSpaceChannelDialog> createState() =>
      _CreateSpaceChannelDialogState();
}

class _CreateSpaceChannelDialogState extends State<CreateSpaceChannelDialog> {
  final _nameCtrl = TextEditingController();
  SpaceChannelKind _kind = SpaceChannelKind.text;

  @override
  void dispose() {
    _nameCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return ChatWorkspaceDialogCard(
      title: 'Create Space Channel',
      submitLabel: 'Create Channel',
      submitKey: const ValueKey('create-space-channel-submit'),
      onSubmit: () {
        final name = _nameCtrl.text.trim();
        if (name.isEmpty) return;
        Navigator.of(context).pop((name: name, kind: _kind));
      },
      children: [
        UiMixField(
          key: const ValueKey('create-space-channel-name'),
          label: 'Channel name',
          controller: _nameCtrl,
          placeholder: 'release-ops',
          autofocus: true,
        ),
        SizedBox(height: tokens.p12),
        Wrap(
          spacing: tokens.p6,
          runSpacing: tokens.p6,
          children: [
            for (final kind in SpaceChannelKind.values)
              InkWell(
                key: ValueKey('channel-kind-option:${kind.name}'),
                onTap: () => setState(() => _kind = kind),
                borderRadius: BorderRadius.circular(tokens.pill),
                child: Container(
                  padding: EdgeInsets.symmetric(
                    horizontal: tokens.p10,
                    vertical: tokens.p4,
                  ),
                  decoration: BoxDecoration(
                    color: _kind == kind ? c.accentTint : c.surfaceSunk,
                    borderRadius: BorderRadius.circular(tokens.pill),
                    border: Border.all(
                      color: _kind == kind ? c.accent : c.borderHairline,
                    ),
                  ),
                  child: Text(
                    kind.name,
                    style: UiType.textStyle(
                      12,
                      weight: FontWeight.w600,
                      color: _kind == kind ? c.accent : c.textBody,
                    ),
                  ),
                ),
              ),
          ],
        ),
      ],
    );
  }
}

class CreateOrJoinSpaceDialog extends StatefulWidget {
  const CreateOrJoinSpaceDialog({super.key});
  @override
  State<CreateOrJoinSpaceDialog> createState() =>
      _CreateOrJoinSpaceDialogState();
}

class _CreateOrJoinSpaceDialogState extends State<CreateOrJoinSpaceDialog> {
  final _ctrl = TextEditingController();
  bool _joinMode = false;
  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final tokens = UiTokens.of(context);
    final createStyle = !_joinMode
        ? UiMixButtonStyle.primary
        : UiMixButtonStyle.secondary;
    final joinStyle = _joinMode
        ? UiMixButtonStyle.primary
        : UiMixButtonStyle.secondary;
    return ChatWorkspaceDialogCard(
      title: _joinMode ? 'Join Space via Invite' : 'Create IntoChat Space',
      submitLabel: _joinMode ? 'Join Space' : 'Create Space',
      submitKey: const ValueKey('space-dialog-submit'),
      onSubmit: () {
        final text = _ctrl.text.trim();
        if (text.isEmpty) return;
        Navigator.of(context).pop((join: _joinMode, value: text));
      },
      children: [
        Row(
          children: [
            Expanded(
              child: UiMixButton.preset(
                key: const ValueKey('space-dialog-tab-create'),
                label: 'New Space',
                style: createStyle,
                onPressed: () => setState(() => _joinMode = false),
              ),
            ),
            SizedBox(width: tokens.p8),
            Expanded(
              child: UiMixButton.preset(
                key: const ValueKey('space-dialog-tab-join'),
                label: 'Redeem Invite',
                style: joinStyle,
                onPressed: () => setState(() => _joinMode = true),
              ),
            ),
          ],
        ),
        SizedBox(height: tokens.p12),
        UiMixField(
          key: const ValueKey('space-dialog-input'),
          label: _joinMode ? 'Invite URI' : 'Space Title',
          controller: _ctrl,
          placeholder: _joinMode
              ? 'intochat://space/v1?space=...'
              : 'Core Engineering',
          autofocus: true,
        ),
      ],
    );
  }
}
