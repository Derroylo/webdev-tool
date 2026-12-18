#!/usr/bin/env bash

# Disable job control
set +m

# Directory the user called the script from, restored after commands that change into workspace folders
ORIG_DIR=$(pwd)

# This file is the entrypoint for the tool and is required for the self-update

# Get the location of this script
SCRIPT=$(readlink -f "$0")
SCRIPTPATH=$(dirname "$SCRIPT")

# Root directory where webdev (stable) and shared folders (certs, secrets) are located
ROOTDIR=$SCRIPTPATH
export WEBDEV_ROOT_DIR="$ROOTDIR"

# Check if .webdev-beta exists in the current directory or any parent directory
find_beta_marker() {
    local dir="$PWD"
    while [ "$dir" != "/" ] && [ -n "$dir" ]; do
        if [ -f "$dir/.webdev-beta" ]; then
            return 0
        fi
        dir=$(dirname "$dir")
    done
    [ -f "/.webdev-beta" ]
}

BETA_DIR="$ROOTDIR/channel/beta"
if find_beta_marker && { [ -f "$BETA_DIR/webdev-tool.dll" ] || [ -f "$BETA_DIR/webdev-tool" ]; }; then
    WEBDEVDIR="$BETA_DIR"
    export WEBDEV_CHANNEL="beta"
else
    WEBDEVDIR="$ROOTDIR"
    export WEBDEV_CHANNEL="stable"
fi

# Helper to run either the DLL via dotnet or the single-file binary
run_webdev() {
    if [ -f "$WEBDEVDIR/webdev-tool.dll" ]; then
        dotnet "$WEBDEVDIR/webdev-tool.dll" "$@"
    else
        "$WEBDEVDIR/webdev-tool" "$@"
    fi
}

# run the application and pass all arguments to it
run_webdev "$@"

# Helper to apply a pending update in a given directory
apply_update() {
    local target_dir="$1"
    if [ -d "$target_dir/update" ]; then
        (
            cd "$target_dir" || exit 1
            # Move all files from the update folder to the target one and remove it afterwards
            rsync -a --exclude='certs/' --exclude='secrets/' --exclude='traefik/' update/* .
            rm -rf update
            if [ -f "webdev.sh" ]; then
                chmod +x webdev.sh
            fi
        )
    fi
}

# Apply pending updates for the active channel and beta channel (e.g. after `webdev update --beta`)
apply_update "$WEBDEVDIR"
if [ "$WEBDEVDIR" != "$BETA_DIR" ]; then
    apply_update "$BETA_DIR"
fi

# Check if we want to start services
if [ -f "$WEBDEVDIR/.services_start" ]; then
    startCommand=$(<"$WEBDEVDIR/.services_start")

    rm "$WEBDEVDIR/.services_start"
    
    if command -v docker-compose &> /dev/null; then
        docker-compose $startCommand
    else
        docker compose $startCommand
    fi
fi

# Check if we want to stop services
if [ -f "$WEBDEVDIR/.services_stop" ]; then
    stopCommand=$(<"$WEBDEVDIR/.services_stop")

    rm "$WEBDEVDIR/.services_stop"

    if command -v docker-compose &> /dev/null; then
        docker-compose $stopCommand
    else
        docker compose $stopCommand
    fi
fi

# Check if we want to change the nodejs version
if [ -f "$WEBDEVDIR/.nodejs" ]; then
    version=$(<"$WEBDEVDIR/.nodejs")

    rm "$WEBDEVDIR/.nodejs"

    NVM_SH="${NVM_DIR:-/usr/local/share/nvm}/nvm.sh"
    [ -s "$NVM_SH" ] || NVM_SH="$HOME/.nvm/nvm.sh"

    if [ -s "$NVM_SH" ]; then
        source "$NVM_SH"
        nvm use "$version"
    fi
fi

# Check if we want to start a devcontainer workspace
if [ -f "$WEBDEVDIR/.devcontainer_up" ]; then
    rm "$WEBDEVDIR/.devcontainer_up"
       
    devcontainer up --workspace-folder .
fi

if [ -f "$WEBDEVDIR/.workspaces_start" ]; then
    WORKSPACE_START_LINES=()
    while IFS= read -r line || [ -n "$line" ]; do
        WORKSPACE_START_LINES+=("$line")
    done < "$WEBDEVDIR/.workspaces_start"
    rm -f "$WEBDEVDIR/.workspaces_start"

    for line in "${WORKSPACE_START_LINES[@]}"; do
        # Check if the line is not empty
        if [ -n "$line" ]; then
            # Paths are relative to the directory where webdev was started
            if [[ "$line" = /* ]]; then
                workspace_dir="$line"
            else
                workspace_dir="$ORIG_DIR/$line"
            fi

            if ! cd "$workspace_dir"; then
                echo "Workspace directory not found: $workspace_dir"
                cd "$ORIG_DIR" || exit 1
                continue
            fi

            devcontainer up --workspace-folder .
            cd "$ORIG_DIR" || exit 1
        fi
    done
       
    # Show a summary of the project and workspaces to help user getting started
    WEBDEV_DISABLE_HEADER=1 run_webdev "info"
fi

if [ -f "$WEBDEVDIR/.workspaces_tasks" ] && [[ ! "$@" == *"--not-main"* ]]; then   
    WORKSPACE_DIR=$(pwd)
    WORKSPACE_TASK_LINES=()
    while IFS= read -r line || [ -n "$line" ]; do
        WORKSPACE_TASK_LINES+=("$line")
    done < "$WEBDEVDIR/.workspaces_tasks"
    rm -f "$WEBDEVDIR/.workspaces_tasks"
    
    for line in "${WORKSPACE_TASK_LINES[@]}"; do
        # Check if the line is not empty
        if [ -n "$line" ]; then
            # Execute the commands given in the variable
            eval "$line"
            cd "$WORKSPACE_DIR" || exit 1
        fi
    done
fi

# Check if we want to open a terminal in the devcontainer or a service container
if [ -f "$WEBDEVDIR/.terminal" ]; then
    read -r id workdir < "$WEBDEVDIR/.terminal"
    
    rm "$WEBDEVDIR/.terminal"

    if [ -n "$workdir" ]; then
        docker exec -it -w "$workdir" "$id" bash
    else
        docker exec -it "$id" sh -c 'if command -v bash >/dev/null 2>&1; then exec bash; else exec sh; fi'
    fi
fi